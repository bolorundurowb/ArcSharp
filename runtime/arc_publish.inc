/* M17.1: Monotonic confined -> shared publication and write barriers.
 *
 * Before a worker thread can observe an object graph (a captured delegate,
 * task result, exception, or static root), arc_publish transitions every
 * reachable object in that graph to shared mode (ARC_FLAG_SHARED in the weak
 * word). Once set, ARC_FLAG_SHARED is never cleared for the rest of the
 * object's lifetime.
 *
 * Ordering:
 *   1. Each newly promoted object sets ARC_FLAG_SHARED with memory_order_release.
 *   2. After the worklist drains, a release fence ensures every promotion and
 *      every prior field initialisation happens-before the subsequent release
 *      store that hands the pointer to another thread.
 *   3. Later stores into a shared container (class field, array element,
 *      WeakReference<T>, or static root once parallel mode is active) call
 *      arc_publish on the stored value BEFORE writing the slot.
 */

static _Atomic int g_parallel_active = 0;

typedef struct PublishList {
    ObjHeader** items;
    size_t len;
    size_t cap;
} PublishList;

static void publish_push(PublishList* list, void* p) {
    ObjHeader* h;
    intptr_t w;
    if (!p) return;
    h = (ObjHeader*)p;
    if (h->type == &arc_stack_array_ti) return;
    w = atomic_load_explicit((_Atomic intptr_t*)&h->weak, memory_order_relaxed);
    if (w & ARC_FLAG_SHARED) return;
    /* Set ARC_FLAG_SHARED before queueing so cycles and aliases are visited once. */
    atomic_fetch_or_explicit((_Atomic intptr_t*)&h->weak, ARC_FLAG_SHARED, memory_order_release);
    if (list->len == list->cap) {
        size_t next = list->cap ? list->cap * 2 : 64;
        ObjHeader** grown = (ObjHeader**)realloc(list->items, next * sizeof(ObjHeader*));
        if (!grown) {
            fprintf(stderr, "OutOfMemoryException: cannot grow publication worklist\n");
            exit(70);
        }
        list->items = grown;
        list->cap = next;
    }
    list->items[list->len++] = h;
}

static void publish_push_weak_target(PublishList* list, void* target) {
    ObjHeader* h;
    if (!target) return;
    h = (ObjHeader*)target;
    if (h->type == &arc_stack_array_ti) return;
    /* Promote live weak targets so concurrent weak promotion never races on a confined object. */
    if (atomic_load_explicit((_Atomic intptr_t*)&h->strong, memory_order_relaxed) > 0) {
        publish_push(list, h);
    }
}

static void publish_slots(PublishList* list, char* base, ArcSlot* slots, intptr_t count) {
    intptr_t i;
    if (!slots) return;
    for (i = 0; i < count; i++) {
        ArcSlot* s = &slots[i];
        if (s->kind == 1) {
            void* p = *(void**)(base + s->offset);
            if (p) publish_push(list, p);
        } else if (s->kind == 2 && s->nested) {
            publish_slots(list, base + s->offset, s->nested->slots, s->nested->slotCount);
        } else if (s->kind == 3) {
            void* p = *(void**)(base + s->offset);
            if (p) publish_push_weak_target(list, p);
        }
    }
}

static void publish_drain(PublishList* list) {
    while (list->len > 0) {
        ObjHeader* h = list->items[--list->len];
        TypeInfo* t = h->type;
        if (!t) continue;
        if (t == &arc_array_ref_ti) {
            intptr_t len = *(intptr_t*)((char*)h + 24);
            void** elems = (void**)((char*)h + ARC_ARRAY_ELEMENTS_OFFSET);
            intptr_t i;
            for (i = 0; i < len; i++) {
                if (elems[i]) publish_push(list, elems[i]);
            }
            continue;
        }
        if (t == &arc_array_struct_ti) {
            TypeInfo* elem = arc_array_elem_type(h);
            intptr_t stride = arc_struct_stride(elem);
            intptr_t len = arc_array_length(h);
            char* elements = (char*)h + ARC_ARRAY_ELEMENTS_OFFSET;
            intptr_t i;
            for (i = 0; i < len; i++) {
                publish_slots(list, elements + i * stride, elem->slots, elem->slotCount);
            }
            continue;
        }
        if (t->deinit == arc_weakref_deinit) {
            void* target = *(void**)((char*)h + 24);
            if (target) publish_push_weak_target(list, target);
            continue;
        }
        publish_slots(list, (char*)h, t->slots, t->slotCount);
    }
    free(list->items);
    atomic_thread_fence(memory_order_release);
}

void arc_publish(void* root) {
    PublishList list = { 0, 0, 0 };
    if (!root) return;
    if (IS_SHARED_RELAXED((ObjHeader*)root)) return;
    publish_push(&list, root);
    if (list.len > 0) {
        publish_drain(&list);
    }
}

int arc_is_shared(void* p) {
    if (!p) return 0;
    return IS_SHARED_RELAXED((ObjHeader*)p) ? 1 : 0;
}

void arc_publish_if_shared(void* container, void* value) {
    if (!container || !value) return;
    if (IS_SHARED_RELAXED((ObjHeader*)container)) {
        arc_publish(value);
    }
}

void arc_publish_struct_if_shared(void* container, void* struct_addr, TypeInfo* struct_ti) {
    PublishList list = { 0, 0, 0 };
    if (!container || !struct_addr || !struct_ti || !struct_ti->slots) return;
    if (!IS_SHARED_RELAXED((ObjHeader*)container)) return;
    publish_slots(&list, (char*)struct_addr, struct_ti->slots, struct_ti->slotCount);
    if (list.len > 0) {
        publish_drain(&list);
    }
}

void arc_publish_static(void* value) {
    if (!value) return;
    if (atomic_load_explicit(&g_parallel_active, memory_order_relaxed)) {
        arc_publish(value);
    }
}

void arc_publish_static_struct(void* struct_addr, TypeInfo* struct_ti) {
    PublishList list = { 0, 0, 0 };
    if (!struct_addr || !struct_ti || !struct_ti->slots) return;
    if (!atomic_load_explicit(&g_parallel_active, memory_order_relaxed)) return;
    publish_slots(&list, (char*)struct_addr, struct_ti->slots, struct_ti->slotCount);
    if (list.len > 0) {
        publish_drain(&list);
    }
}

void arc_publish_all_roots(void) {
    intptr_t i;
    atomic_store_explicit(&g_parallel_active, 1, memory_order_release);
    if (!g_roots) return;
    for (i = 0; i < g_root_count; i++) {
        void* p = *g_roots[i];
        if (p) arc_publish(p);
    }
}

/* ---- M17.2: Safe shared slot loads and replacements ------------------ */
/* Confined containers keep the plain, lock-free fast path. Shared containers
   and static slots (when parallel work is active) acquire the slot's stripe
   lock while retaining or swapping the pointer, and always release the
   displaced value outside the lock so finalisers never run under a lock. */

void* arc_load_strong_container(void* container, void** slot) {
    void* p;
    if (container && IS_SHARED_RELAXED((ObjHeader*)container)) {
        arc_slot_lock(slot);
        p = *slot;
        if (p) arc_retain(p);
        arc_slot_unlock(slot);
        return p;
    }
    p = *slot;
    if (p) arc_retain(p);
    return p;
}

void* arc_load_strong_static(void** slot) {
    void* p;
    if (atomic_load_explicit(&g_parallel_active, memory_order_relaxed)) {
        arc_slot_lock(slot);
        p = *slot;
        if (p) arc_retain(p);
        arc_slot_unlock(slot);
        return p;
    }
    p = *slot;
    if (p) arc_retain(p);
    return p;
}

void arc_assign_take_container(void* container, void** slot, void* v) {
    void* old;
    if (container && IS_SHARED_RELAXED((ObjHeader*)container)) {
        if (v) arc_publish(v);
        arc_slot_lock(slot);
        old = *slot;
        *slot = v;
        arc_slot_unlock(slot);
        if (old) arc_release(old);
        return;
    }
    old = *slot;
    *slot = v;
    if (old) arc_release(old);
}

void arc_assign_take_static(void** slot, void* v) {
    void* old;
    if (atomic_load_explicit(&g_parallel_active, memory_order_relaxed)) {
        if (v) arc_publish(v);
        arc_slot_lock(slot);
        old = *slot;
        *slot = v;
        arc_slot_unlock(slot);
        if (old) arc_release(old);
        return;
    }
    old = *slot;
    *slot = v;
    if (old) arc_release(old);
}

void arc_store_weak_container(void* container, void** slot, void* v) {
    void* old;
    if (container && IS_SHARED_RELAXED((ObjHeader*)container)) {
        if (v) arc_publish(v);
        if (v) arc_weak_retain(v);
        arc_slot_lock(slot);
        old = *slot;
        *slot = v;
        arc_slot_unlock(slot);
        if (old) arc_weak_release(old);
        return;
    }
    arc_store_weak(slot, v);
}

void arc_store_weak_static(void** slot, void* v) {
    void* old;
    if (atomic_load_explicit(&g_parallel_active, memory_order_relaxed)) {
        if (v) arc_publish(v);
        if (v) arc_weak_retain(v);
        arc_slot_lock(slot);
        old = *slot;
        *slot = v;
        arc_slot_unlock(slot);
        if (old) arc_weak_release(old);
        return;
    }
    arc_store_weak(slot, v);
}

#ifdef ARC_VERIFY
static void check_shared_slots(char* base, ArcSlot* slots, intptr_t count) {
    intptr_t i;
    if (!slots) return;
    for (i = 0; i < count; i++) {
        ArcSlot* s = &slots[i];
        if (s->kind == 1) {
            ObjHeader* child = (ObjHeader*)*(void**)(base + s->offset);
            if (child && child->type != &arc_stack_array_ti && !IS_SHARED_RELAXED(child)) {
                check_fail("publication", "shared object references confined object");
            }
        } else if (s->kind == 2 && s->nested) {
            check_shared_slots(base + s->offset, s->nested->slots, s->nested->slotCount);
        }
    }
}

static void check_shared_invariants(ObjHeader* h) {
    TypeInfo* t;
    if (!checks_on() || !h || !IS_SHARED_RELAXED(h)) return;
    t = h->type;
    if (!t) return;
    if (t == &arc_array_ref_ti) {
        intptr_t len = *(intptr_t*)((char*)h + 24);
        void** elems = (void**)((char*)h + ARC_ARRAY_ELEMENTS_OFFSET);
        intptr_t i;
        for (i = 0; i < len; i++) {
            ObjHeader* child = (ObjHeader*)elems[i];
            if (child && child->type != &arc_stack_array_ti && !IS_SHARED_RELAXED(child)) {
                check_fail("publication", "shared array references confined object");
            }
        }
        return;
    }
    if (t == &arc_array_struct_ti) {
        TypeInfo* elem = arc_array_elem_type(h);
        intptr_t stride = arc_struct_stride(elem);
        intptr_t len = arc_array_length(h);
        char* elements = (char*)h + ARC_ARRAY_ELEMENTS_OFFSET;
        intptr_t i;
        for (i = 0; i < len; i++) {
            check_shared_slots(elements + i * stride, elem->slots, elem->slotCount);
        }
        return;
    }
    check_shared_slots((char*)h, t->slots, t->slotCount);
}
#else
static void check_shared_invariants(ObjHeader* h) { (void)h; }
#endif
