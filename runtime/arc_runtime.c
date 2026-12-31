/*
 * ArcSharp runtime — Automatic Reference Counting support for the GC-less
 * executables produced by the ArcSharp compiler.
 *
 * Confined objects use non-atomic counts; published objects use atomic counts.
 *
 * Object memory layout (all slots are 8 bytes; "uniform slot" model):
 *   offset  0 : intptr_t strong        reference count
 *   offset  8 : intptr_t weak          weak count (+1 while object is live) in the
 *                                      low 32 bits, then the finalisation flags
 *   offset 16 : TypeInfo* type         type descriptor
 *   offset 24 : first field / array length / string length / WeakReference slot
 *   offset 32 : UTF-16 string units, or the element TypeInfo* of an array
 *   offset 40 : exact element type identity
 *   offset 48 : array elements (one or more 8-byte slots per element)
 */
/* getenv is the portable way to read runtime options. The MSVC headers mark it
   deprecated in favour of _dupenv_s, which is not portable. */
#define _CRT_SECURE_NO_WARNINGS
#ifdef _WIN32
#define _CRT_RAND_S
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <winsock2.h>
#include <ws2tcpip.h>
#endif
#ifndef _WIN32
#define _DEFAULT_SOURCE
#endif
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <wchar.h>
#endif
#include <stdatomic.h>

typedef struct TypeInfo TypeInfo;
typedef struct ArcReflection ArcReflection;

typedef struct ObjHeader {
    intptr_t  strong;
    intptr_t  weak;
    TypeInfo* type;
} ObjHeader;

/* The weak word holds the weak count in its low 32 bits. The two flags sit
   above it so the header keeps its three 8-byte slots, and every field offset
   in the emitter stays where it is. Only this file reads them. */
#define ARC_WEAK_COUNT_MASK   ((intptr_t)0xFFFFFFFF)
#define ARC_FLAG_NO_FINALISE  ((intptr_t)1 << 32) /* GC.SuppressFinalize was called  */
#define ARC_FLAG_FINALISING   ((intptr_t)1 << 33) /* the finaliser chain is running  */
#define ARC_FLAG_SHARED       ((intptr_t)1 << 34) /* published across threads (M17)  */
#define ARC_FLAG_MONITOR      ((intptr_t)1 << 35) /* has a native monitor entry      */
#define ARC_FINALISE_BIAS     ((intptr_t)1 << 48) /* prevents weak promotion ABA     */
#define WEAK_COUNT(h)         ((h)->weak & ARC_WEAK_COUNT_MASK)
#define IS_SHARED_RELAXED(h)  ((atomic_load_explicit((_Atomic intptr_t*)&(h)->weak, memory_order_relaxed) & ARC_FLAG_SHARED) != 0)

/* Strong-edge metadata emitted next to each class and struct TypeInfo.
   kind 1 is a strong reference slot. kind 2 is an inline struct, and nested
   points at that struct's TypeInfo so the walk continues at this offset.
   Weak slots are omitted: they are not ownership edges. The registry that
   uses this metadata never retains, releases, or frees the objects it sees. */
typedef struct ArcSlot {
    intptr_t  offset;
    int32_t   kind;
    int32_t   flags;
    TypeInfo* nested;
} ArcSlot;

struct TypeInfo {
    const char* name;
    intptr_t    instanceSize;
    void      (*deinit)(void*);
    void**      vtable;
    intptr_t    vtableLen;
    void**      itable;
    intptr_t    itableLen;
    TypeInfo*   base;
    ArcSlot*    slots;
    intptr_t    slotCount;
    /* Runs the user finalisers of this class and its bases, derived first.
       Null when the class and its bases declare none. */
    void      (*finalizer)(void*);
    ArcReflection* reflection;
};

int arc_is_instance(void* obj, TypeInfo* target);

static TypeInfo arc_stack_array_ti = { "<stack[]>" };

void arc_reflect_clear(void);
void arc_publish(void* root);

static void*** g_roots = 0;
static intptr_t g_root_count = 0;

void arc_set_roots(void*** roots, intptr_t count) {
    g_roots = roots;
    g_root_count = count;
}

static void check_shared_invariants(ObjHeader* h);
static void arc_monitor_forget(ObjHeader* h);

/* ---- accounting and verification (ARC_VERIFY builds only) ------------- */
/* The counters, the [arc] line, checking mode and the leak report exist only
   when the runtime is built with -DARC_VERIFY, which `arcsharp --verify`
   passes. A release build keeps none of them, so its retains and releases do
   no accounting work. */
#ifdef ARC_VERIFY
#define ARC_ACCOUNT(stmt) do { stmt; } while (0)
/* long long, not long: C long is 32 bits on Windows (LLP64). */
static _Atomic long long g_alloc = 0;          /* total objects allocated                    */
static _Atomic long long g_dead  = 0;          /* objects whose strong count reached 0        */
static _Atomic long long g_free  = 0;          /* allocations actually freed (weak hit 0)     */
static _Atomic long long g_retain = 0;         /* strong-count increments after allocation   */
static _Atomic long long g_release = 0;        /* strong-count decrements                     */
static _Atomic long long g_shared_retain = 0;  /* atomic retains on shared objects (M17)     */
static _Atomic long long g_shared_release = 0; /* atomic releases on shared objects (M17)    */
static atomic_flag g_verify_lock = ATOMIC_FLAG_INIT;
static void verify_lock(void) { while (atomic_flag_test_and_set_explicit(&g_verify_lock, memory_order_acquire)) {} }
static void verify_unlock(void) { atomic_flag_clear_explicit(&g_verify_lock, memory_order_release); }
static void arc_inc(_Atomic long long* counter) { atomic_fetch_add_explicit(counter, 1, memory_order_relaxed); }
#else
#define ARC_ACCOUNT(stmt) ((void)0)
#endif

typedef struct ArcAllocFrame {
    const char* method;
    struct ArcAllocFrame* caller;
} ArcAllocFrame;

#ifdef ARC_VERIFY
static _Thread_local ArcAllocFrame* g_alloc_frame;
#define ARC_ALLOC_STACK_LIMIT 16

/* Registry of objects with storage still owned by ARC. Nodes are plain
   malloc blocks and do not count towards ARC accounting. Checking mode looks
   an object up on every retain and release, so the registry is a hash table
   keyed by address: a list made each check cost one step per live object. */
typedef struct ArcRec {
    ObjHeader*    obj;
    const char*   site;
    struct ArcRec* next;      /* next record in the same bucket, or in the quarantine */
    int           leak_index; /* position in the leak report, or -1 */
    unsigned      depth;
    int           stack_truncated;
    const char*   methods[];
} ArcRec;

static ArcRec** g_rec_buckets = 0;
static size_t g_rec_capacity = 0;   /* a power of two, or 0 before the first record */
static size_t g_rec_count = 0;
static ArcRec* g_quarantine = 0;
static int g_leaks = -1; /* -1 unknown, 0 off, 1 on */
static int g_checks = -1;
static int g_stats = -1;
static void arc_report_leaks(void);

static void check_fail(const char* operation, const char* reason) {
    fprintf(stderr, "[arc-check] %s: %s\n", operation, reason);
    exit(70);
}

static void free_quarantine(void) {
    while (g_quarantine) {
        ArcRec* r = g_quarantine;
        g_quarantine = r->next;
        free(r->obj);
        free(r);
    }
}

static int checks_on(void) {
    if (g_checks < 0) {
        const char* e = getenv("ARC_CHECK");
        g_checks = e && strcmp(e, "1") == 0;
        if (g_checks && atexit(free_quarantine) != 0) {
            check_fail("initialisation", "cannot register quarantine cleanup");
        }
    }
    return g_checks;
}

/* Allocations are 16-byte aligned, so the low bits carry no information. The
   multiply spreads the rest across the bucket index. */
static size_t rec_bucket(const void* p, size_t capacity) {
    uint64_t key = (uint64_t)(uintptr_t)p >> 4;
    key ^= key >> 33;
    key *= 0xff51afd7ed558ccdULL;
    key ^= key >> 33;
    return (size_t)key & (capacity - 1);
}

static ArcRec* rec_find(const void* p) {
    ArcRec* r;
    if (!g_rec_capacity) return 0;
    for (r = g_rec_buckets[rec_bucket(p, g_rec_capacity)]; r; r = r->next) {
        if (r->obj == p) return r;
    }
    return 0;
}

/* Returns 0 when the table cannot grow. */
static int rec_insert(ArcRec* rec) {
    size_t bucket;
    if (g_rec_count >= g_rec_capacity) {
        size_t capacity = g_rec_capacity ? g_rec_capacity * 2 : 1024;
        ArcRec** buckets = (ArcRec**)calloc(capacity, sizeof(ArcRec*));
        size_t i;
        if (!buckets) return 0;
        for (i = 0; i < g_rec_capacity; i++) {
            ArcRec* r = g_rec_buckets[i];
            while (r) {
                ArcRec* next = r->next;
                size_t target = rec_bucket(r->obj, capacity);
                r->next = buckets[target];
                buckets[target] = r;
                r = next;
            }
        }
        free(g_rec_buckets);
        g_rec_buckets = buckets;
        g_rec_capacity = capacity;
    }
    bucket = rec_bucket(rec->obj, g_rec_capacity);
    rec->next = g_rec_buckets[bucket];
    g_rec_buckets[bucket] = rec;
    g_rec_count++;
    return 1;
}

static ArcRec* rec_remove(const void* p) {
    ArcRec** pp;
    if (!g_rec_capacity) return 0;
    for (pp = &g_rec_buckets[rec_bucket(p, g_rec_capacity)]; *pp; pp = &(*pp)->next) {
        if ((*pp)->obj == p) {
            ArcRec* found = *pp;
            *pp = found->next;
            found->next = 0;
            g_rec_count--;
            return found;
        }
    }
    return 0;
}

static void check_header(const char* operation, const ObjHeader* h, int needs_live) {
    intptr_t s, w;
    if (!checks_on()) {
        return;
    }
    verify_lock();
    int found = rec_find(h) != 0;
    verify_unlock();
    if (!found) {
        check_fail(operation, "freed or untracked object");
    }
    s = atomic_load_explicit((_Atomic intptr_t*)&h->strong, memory_order_relaxed);
    w = atomic_load_explicit((_Atomic intptr_t*)&h->weak, memory_order_relaxed);
    if (s < 0) {
        check_fail(operation, "negative strong count");
    }
    if (needs_live && s == 0) {
        check_fail(operation, "dead object");
    }
    if ((w & ARC_WEAK_COUNT_MASK) == 0) {
        check_fail(operation, "non-positive weak count");
    }
}

static int leaks_on(void) {
    if (g_leaks < 0) {
        const char* e = getenv("ARC_LEAKS");
        g_leaks = (e && e[0] != '\0' && e[0] != '0') ? 1 : 0;
    }
    return g_leaks;
}

/* The emitter supplies a frame in each method's stack storage. It leaves
   through func.exit even when an exception is pending. */
void arc_alloc_frame_enter(ArcAllocFrame* frame, const char* method) {
    if (leaks_on()) {
        frame->method = method;
        frame->caller = g_alloc_frame;
        g_alloc_frame = frame;
    }
}

void arc_alloc_frame_leave(ArcAllocFrame* frame) {
    if (g_alloc_frame == frame) g_alloc_frame = frame->caller;
}

/* Printed only. The counters themselves always advance, so a report from an
   early runtime failure still shows the operations performed so far. */
static int stats_on(void) {
    if (g_stats < 0) {
        const char* e = getenv("ARC_STATS");
        g_stats = e && strcmp(e, "1") == 0;
    }
    return g_stats;
}

static void track(ObjHeader* h, const char* site) {
    ArcRec* r;
    ArcAllocFrame* frame;
    unsigned depth = 0;
    int truncated;
    if (!checks_on() && !leaks_on()) {
        return;
    }
    for (frame = g_alloc_frame; frame && depth < ARC_ALLOC_STACK_LIMIT; frame = frame->caller) {
        depth++;
    }
    truncated = frame != 0;
    r = (ArcRec*)malloc(sizeof(ArcRec) + depth * sizeof(r->methods[0]));
    if (r) {
        r->obj = h;
        r->site = site ? site : "-";
        r->next = 0;
        r->leak_index = -1;
        r->depth = depth;
        r->stack_truncated = truncated;
        frame = g_alloc_frame;
        for (depth = 0; depth < r->depth; depth++) {
            r->methods[depth] = frame->method;
            frame = frame->caller;
        }
        verify_lock();
        int inserted = rec_insert(r);
        verify_unlock();
        if (inserted) {
            return;
        }
        free(r);
    }
    if (checks_on()) {
        check_fail("allocation", "cannot track object");
    }
}

static void retire(ObjHeader* h) {
    verify_lock();
    ArcRec* dead = rec_remove(h);
    if (dead && checks_on()) {
        /* Prevent address reuse from making a stale pointer appear valid. */
        dead->next = g_quarantine;
        g_quarantine = dead;
        verify_unlock();
        return;
    }
    verify_unlock();
    if (dead) {
        free(dead);
    }
    free(h);
}

void arc_report(void) {
    long long alloc = atomic_load_explicit(&g_alloc, memory_order_relaxed);
    long long dead = atomic_load_explicit(&g_dead, memory_order_relaxed);
    long long freed = atomic_load_explicit(&g_free, memory_order_relaxed);
    fprintf(stderr, "[arc] alloc=%lld dead=%lld freed=%lld live=%lld\n",
            alloc, dead, freed, alloc - dead);
    if (stats_on()) {
        fprintf(stderr, "[arc-stats] retain=%lld release=%lld\n",
                atomic_load_explicit(&g_retain, memory_order_relaxed),
                atomic_load_explicit(&g_release, memory_order_relaxed));
    }
    const char* shared_stats = getenv("ARC_SHARED_STATS");
    if (shared_stats && strcmp(shared_stats, "1") == 0) {
        fprintf(stderr, "[arc-shared] retain=%lld release=%lld\n",
                atomic_load_explicit(&g_shared_retain, memory_order_relaxed),
                atomic_load_explicit(&g_shared_release, memory_order_relaxed));
    }
    if (leaks_on()) arc_report_leaks();
}

int64_t arc_shared_retain_count(void) {
    return (int64_t)atomic_load_explicit(&g_shared_retain, memory_order_relaxed);
}

int64_t arc_shared_release_count(void) {
    return (int64_t)atomic_load_explicit(&g_shared_release, memory_order_relaxed);
}

#else
static void check_header(const char* operation, const ObjHeader* h, int needs_live) {
    (void)operation; (void)h; (void)needs_live;
}
static int checks_on(void) { return 0; }
static void check_fail(const char* operation, const char* reason) { (void)operation; (void)reason; exit(70); }
static void track(ObjHeader* h, const char* site) { (void)h; (void)site; }
static void retire(ObjHeader* h) { free(h); }
void arc_alloc_frame_enter(ArcAllocFrame* frame, const char* method) { (void)frame; (void)method; }
void arc_alloc_frame_leave(ArcAllocFrame* frame) { (void)frame; }
void arc_report(void) {}
int64_t arc_shared_retain_count(void) { return 0; }
int64_t arc_shared_release_count(void) { return 0; }
#endif

/* ---- core retain / release ------------------------------------------- */
/* Out of memory ends the program. OutOfMemoryException is not raised, because
   raising it would itself need an allocation. */
static void* arc_zalloc(size_t size, const char* what) {
    void* p = calloc(1, size);
    if (!p) {
        fprintf(stderr, "OutOfMemoryException: cannot allocate %s\n", what);
        exit(70);
    }
    return p;
}

void* arc_alloc(TypeInfo* type, const char* site) {
    ObjHeader* h = (ObjHeader*)arc_zalloc((size_t)type->instanceSize, "an object");
    h->strong = 1;
    h->weak   = 1;
    h->type   = type;
    ARC_ACCOUNT(g_alloc++);
    track(h, site);
    return h;
}

void arc_retain(void* p) {
    if (p) {
        ObjHeader* h = (ObjHeader*)p;
        if (h->type == &arc_stack_array_ti) return;
        check_header("retain", h, 1);
        if (IS_SHARED_RELAXED(h)) {
            atomic_fetch_add_explicit((_Atomic intptr_t*)&h->strong, 1, memory_order_relaxed);
            ARC_ACCOUNT(arc_inc(&g_shared_retain));
        } else {
            h->strong++;
        }
        ARC_ACCOUNT(arc_inc(&g_retain));
    }
}

void arc_weak_retain(void* p) {
    if (p) {
        ObjHeader* h = (ObjHeader*)p;
        check_header("weak retain", h, 0);
        if (IS_SHARED_RELAXED(h)) {
            atomic_fetch_add_explicit((_Atomic intptr_t*)&h->weak, 1, memory_order_relaxed);
        } else {
            h->weak++;
        }
    }
}

void arc_weak_release(void* p) {
    if (!p) return;
    ObjHeader* h = (ObjHeader*)p;
    check_header("weak release", h, 0);
    intptr_t remaining;
    if (IS_SHARED_RELAXED(h)) {
        intptr_t prev = atomic_fetch_sub_explicit((_Atomic intptr_t*)&h->weak, 1, memory_order_acq_rel);
        remaining = (prev - 1) & ARC_WEAK_COUNT_MASK;
    } else {
        h->weak--;
        remaining = WEAK_COUNT(h);
    }
    if (remaining == 0) {
        if (checks_on() && atomic_load_explicit((_Atomic intptr_t*)&h->strong, memory_order_relaxed) > 0) {
            check_fail("weak release", "lost implicit weak reference");
        }
        retire(h);
        ARC_ACCOUNT(arc_inc(&g_free));
    }
}

/* ---- exceptions ------------------------------------------------------- */
/* An exception in flight is the one reference held in arc_exception, and it
   counts as an owned (+1) reference. Compiled code never unwinds the stack.
   After a call or a runtime check that can fail, it loads arc_exception and
   leaves through its cleanup code when the value is not null. That is how
   every unwind path runs the same releases, and the same finalisers, as a
   normal exit. A catch block takes the reference out of the global, and the
   code that handles a failure inside a finaliser or at the top of Main
   releases it.

   The language raises exceptions without running a constructor. The class of
   System.Exception keeps its message in the first field, at offset 24, and
   the classes the runtime raises are registered by the compiled program in the
   order of the ARC_EXC_* values below. */
static _Thread_local void* arc_exception = 0;

void* arc_get_exception(void) {
    return arc_exception;
}

void arc_set_exception(void* ex) {
    arc_exception = ex;
}

void arc_worker_shutdown(void);

enum {
    ARC_EXC_NULL_REFERENCE,
    ARC_EXC_INDEX_OUT_OF_RANGE,
    ARC_EXC_INVALID_CAST,
    ARC_EXC_DIVIDE_BY_ZERO,
    ARC_EXC_OVERFLOW,
    ARC_EXC_ARRAY_TYPE_MISMATCH,
    ARC_EXC_ARGUMENT_NULL,
    ARC_EXC_ARGUMENT_OUT_OF_RANGE,
    ARC_EXC_FORMAT,
    ARC_EXC_ARGUMENT,
    ARC_EXC_KIND_COUNT
};

#define ARC_EXC_MESSAGE_OFFSET 24

static TypeInfo** g_exc_types = 0;
static intptr_t g_exc_count = 0;

void arc_release(void* p);
static void* arc_str_new(const char* data, intptr_t len, const char* site);
static void arc_str_write(FILE* stream, void* s);

void arc_set_exception_types(TypeInfo** types, intptr_t count) {
    g_exc_types = types;
    g_exc_count = count;
}

void arc_throw(void* ex);

static void arc_raise(int kind, const char* message) {
    TypeInfo* type = (g_exc_types && kind < g_exc_count) ? g_exc_types[kind] : 0;
    void* ex;
    if (!type) {
        fprintf(stderr, "RuntimeError: %s\n", message);
        arc_report();
        exit(70);
    }
    ex = arc_alloc(type, "<runtime>");
    *(void**)((char*)ex + ARC_EXC_MESSAGE_OFFSET) = arc_str_new(message, (intptr_t)strlen(message), "<runtime>");
    arc_throw(ex);
}

/* Takes the caller's reference. Throwing null raises NullReferenceException. */
void arc_throw(void* ex) {
    if (!ex) {
        arc_raise(ARC_EXC_NULL_REFERENCE, "Object reference not set to an instance of an object.");
        return;
    }
    if (arc_exception) {
        void* old = arc_exception;
        arc_exception = 0;
        arc_release(old);
    }
    arc_exception = ex;
}

/* Prints "Type: message", the form used for an unhandled exception and for one
   that escaped a finaliser. */
static void arc_print_exception(void* ex) {
    ObjHeader* h = (ObjHeader*)ex;
    void* message = *(void**)((char*)ex + ARC_EXC_MESSAGE_OFFSET);
    const char* name = (h->type && h->type->name) ? h->type->name : "?";
    if (message) {
        fprintf(stderr, "%s: ", name);
        arc_str_write(stderr, message);
        fputc('\n', stderr);
    } else {
        fprintf(stderr, "%s\n", name);
    }
}

/* Called when Main returns with an exception in flight. The reference is
   released first so the accounting line still shows a balanced program. */
void arc_unhandled(void) {
    void* ex = arc_exception;
    arc_exception = 0;
    arc_worker_shutdown();
    fputs("Unhandled exception. ", stderr);
    arc_print_exception(ex);
    arc_release(ex);
    arc_reflect_clear();
    arc_report();
    exit(70);
}

/* A finaliser that throws is reported and then ignored: the exception does not
   reach the code that released the last reference, and teardown carries on. */
void arc_finaliser_exception(void* self) {
    void* ex = arc_exception;
    ObjHeader* h = (ObjHeader*)self;
    if (!ex) return;
    arc_exception = 0;
    fprintf(stderr, "[arc] exception in finaliser of %s ignored: ",
            (h && h->type && h->type->name) ? h->type->name : "?");
    arc_print_exception(ex);
    arc_release(ex);
}

void arc_null_check(void* p) {
    if (!p) {
        arc_raise(ARC_EXC_NULL_REFERENCE, "Object reference not set to an instance of an object.");
    }
}

void arc_cast_check(void* obj, TypeInfo* target) {
    char message[256];
    if (!obj || arc_is_instance(obj, target)) return;
    snprintf(message, sizeof message, "Unable to cast object of type '%s' to type '%s'.",
             ((ObjHeader*)obj)->type->name, target->name);
    arc_raise(ARC_EXC_INVALID_CAST, message);
}

void arc_overflow_check(int overflowed) {
    if (overflowed) {
        arc_raise(ARC_EXC_OVERFLOW, "Arithmetic operation resulted in an overflow.");
    }
}

/* Integer division and remainder. bits is 0 for an unsigned operation, which
   can only fail on a zero divisor, and 32 or 64 for a signed one, which can
   also overflow. The operands arrive widened to 64 bits. */
void arc_div_check(long long a, long long b, int bits) {
    if (b == 0) {
        arc_raise(ARC_EXC_DIVIDE_BY_ZERO, "Attempted to divide by zero.");
    } else if (b == -1 && ((bits == 32 && a == INT32_MIN) || (bits == 64 && a == INT64_MIN))) {
        arc_raise(ARC_EXC_OVERFLOW, "Arithmetic operation resulted in an overflow.");
    }
}

/* ---- destruction ------------------------------------------------------ */
/* An object whose strong count reached zero goes through three steps: its user
   finalisers, the generated teardown that releases its fields, and the drop of
   its implicit weak count. A child that reaches zero during the teardown is
   queued instead of destroyed on the spot, so a long chain of objects is
   destroyed by a loop and not by one stack frame per link. The queue is
   ordered so the children are destroyed in the order a recursive release
   would have used: the first field's whole subtree, then the second field's. */
static _Thread_local ObjHeader** g_pending = 0;
static _Thread_local size_t g_pending_len = 0;
static _Thread_local size_t g_pending_cap = 0;
static _Thread_local int g_in_teardown = 0;

static void arc_thread_cleanup(void) {
    if (g_pending) {
        free(g_pending);
        g_pending = 0;
        g_pending_len = 0;
        g_pending_cap = 0;
    }
}

static void pending_push(ObjHeader* h) {
    if (g_pending_len == g_pending_cap) {
        size_t cap = g_pending_cap ? g_pending_cap * 2 : 64;
        ObjHeader** grown = (ObjHeader**)realloc(g_pending, cap * sizeof(ObjHeader*));
        if (!grown) {
            fprintf(stderr, "OutOfMemoryException: cannot queue an object for destruction\n");
            exit(70);
        }
        g_pending = grown;
        g_pending_cap = cap;
    }
    g_pending[g_pending_len++] = h;
}

void arc_report(void);

/* The count is held at one while the finalisers run. Their own retains and
   releases of the object, such as a call on 'this', then balance without
   reaching zero a second time. A count above one afterwards means a finaliser
   stored the object somewhere, which would hand out a reference to memory that
   is about to be freed. */
static void run_finalisers(ObjHeader* h) {
    TypeInfo* t = h->type;
    void* outer;
    intptr_t w = atomic_load_explicit((_Atomic intptr_t*)&h->weak, memory_order_acquire);
    int shared = (w & ARC_FLAG_SHARED) != 0;
    if (w & ARC_FLAG_NO_FINALISE) return;
    /* A release can happen while an exception is in flight, on an unwind path.
       The finaliser must not see that exception as its own, so it is set aside
       and put back afterwards. */
    outer = arc_exception;
    arc_exception = 0;
    if (shared) {
        atomic_fetch_or_explicit((_Atomic intptr_t*)&h->weak, ARC_FLAG_FINALISING, memory_order_release);
        atomic_store_explicit((_Atomic intptr_t*)&h->strong, ARC_FINALISE_BIAS, memory_order_release);
    } else {
        h->weak |= ARC_FLAG_FINALISING;
        h->strong = ARC_FINALISE_BIAS;
    }
    t->finalizer(h);
    arc_finaliser_exception(h);
    arc_exception = outer;
    intptr_t leftover;
    if (shared) {
        leftover = atomic_fetch_sub_explicit((_Atomic intptr_t*)&h->strong, ARC_FINALISE_BIAS, memory_order_acq_rel) - ARC_FINALISE_BIAS;
    } else {
        h->strong -= ARC_FINALISE_BIAS;
        leftover = h->strong;
    }
    if (leftover != 0) {
        fprintf(stderr, "ResurrectionException: a finaliser of %s kept a reference to the object it was finalising\n",
                t->name ? t->name : "?");
        arc_report();
        exit(70);
    }
    if (shared) {
        atomic_fetch_and_explicit((_Atomic intptr_t*)&h->weak, ~ARC_FLAG_FINALISING, memory_order_release);
    } else {
        h->weak &= ~ARC_FLAG_FINALISING;
    }
}

static void arc_destroy(ObjHeader* h) {
    size_t base, mark, i, j;
    if (g_in_teardown) {
        pending_push(h);
        return;
    }
    base = g_pending_len;
    pending_push(h);
    while (g_pending_len > base) {
        ObjHeader* o = g_pending[--g_pending_len];
        check_shared_invariants(o);
        if (o->type && o->type->finalizer) run_finalisers(o);
        mark = g_pending_len;
        g_in_teardown = 1;
        if (o->type && o->type->deinit) o->type->deinit(o);
        g_in_teardown = 0;
        for (i = mark, j = g_pending_len; i + 1 < j; i++, j--) {
            ObjHeader* swap = g_pending[i];
            g_pending[i] = g_pending[j - 1];
            g_pending[j - 1] = swap;
        }
        if (atomic_load_explicit((_Atomic intptr_t*)&o->weak, memory_order_relaxed) & ARC_FLAG_MONITOR) {
            arc_monitor_forget(o);
        }
        ARC_ACCOUNT(g_dead++);
        arc_weak_release(o);   /* drop the implicit live weak count */
    }
}

void arc_release(void* p) {
    if (!p) return;
    ObjHeader* h = (ObjHeader*)p;
    if (h->type == &arc_stack_array_ti) return;
    check_header("release", h, 1);
    ARC_ACCOUNT(arc_inc(&g_release));
    if (IS_SHARED_RELAXED(h)) {
        ARC_ACCOUNT(arc_inc(&g_shared_release));
        if (atomic_fetch_sub_explicit((_Atomic intptr_t*)&h->strong, 1, memory_order_acq_rel) == 1) {
            arc_destroy(h);
        }
    } else {
        if (--h->strong == 0) arc_destroy(h);
    }
}

/* GC.SuppressFinalize: skips the user finalisers at the last release. The
   field release and the reclamation still happen. */
void arc_suppress_finalize(void* p) {
    if (!p) return;
    ObjHeader* h = (ObjHeader*)p;
    check_header("suppress finalize", h, 1);
    if (IS_SHARED_RELAXED(h)) {
        atomic_fetch_or_explicit((_Atomic intptr_t*)&h->weak, ARC_FLAG_NO_FINALISE, memory_order_release);
    } else {
        h->weak |= ARC_FLAG_NO_FINALISE;
    }
}

/* ---- slot assignment ------------------------------------------------- */
/* take ownership of an already-+1 value, releasing the previous occupant */
void arc_assign_take(void** slot, void* v) {
    void* old = *slot;
    *slot = v;
    if (old) arc_release(old);
}

/* general strong store: retains new, releases old */
void arc_store_strong(void** slot, void* v) {
    if (v) arc_retain(v);
    void* old = *slot;
    *slot = v;
    if (old) arc_release(old);
}

/* weak store: weak-retains new, weak-releases old */
void arc_store_weak(void** slot, void* v) {
    if (v) arc_weak_retain(v);
    void* old = *slot;
    *slot = v;
    if (old) arc_weak_release(old);
}

#ifdef ARC_LIBRARY
/* The gate protects the boundary state. Only the initialising thread may
   reach the non-atomic runtime, and even that thread cannot re-enter it. */
static atomic_flag arc_library_gate = ATOMIC_FLAG_INIT;
static _Thread_local int arc_library_owner;
static int arc_library_state; /* 0 = fresh, 1 = active, 2 = shut down */

int arc_library_begin(int expected) {
    if (atomic_flag_test_and_set(&arc_library_gate)) return 3;
    int status = 0;
    if (arc_library_state != expected) status = 2;
    else if (expected == 1 && !arc_library_owner) status = 4;
    if (status) atomic_flag_clear(&arc_library_gate);
    return status;
}

int arc_library_end(int next_state) {
    void* exception = arc_exception;
    int status = exception != NULL;
    arc_exception = NULL;
    arc_release(exception);
    if (next_state >= 0) {
        arc_library_state = next_state;
        arc_library_owner = next_state == 1;
    }
    if (next_state == 2) arc_report();
    atomic_flag_clear(&arc_library_gate);
    return status;
}

void arc_library_clear(void*** strong, intptr_t strong_count, void*** weak, intptr_t weak_count) {
    int released;
    do {
        released = 0;
        for (intptr_t i = 0; i < strong_count; i++) {
            if (*strong[i]) {
                arc_assign_take(strong[i], NULL);
                released = 1;
            }
        }
        /* A finaliser can repopulate an earlier static slot. */
    } while (released);
    for (intptr_t i = 0; i < weak_count; i++) arc_store_weak(weak[i], NULL);
    arc_reflect_clear();
}
#endif

/* ---- striped slot locks for shared reference acquisition (M17.2) ------ */
#define ARC_SLOT_LOCKS 256
static atomic_flag g_slot_locks[ARC_SLOT_LOCKS];

static size_t arc_slot_stripe(const void* slot) {
    uint64_t k = (uint64_t)(uintptr_t)slot >> 3;
    k ^= k >> 17;
    return (size_t)(k & (ARC_SLOT_LOCKS - 1));
}

static void arc_slot_lock(const void* slot) {
    atomic_flag* lock = &g_slot_locks[arc_slot_stripe(slot)];
    while (atomic_flag_test_and_set_explicit(lock, memory_order_acquire)) {}
}

static void arc_slot_unlock(const void* slot) {
    atomic_flag_clear_explicit(&g_slot_locks[arc_slot_stripe(slot)], memory_order_release);
}

/* load a weak reference; returns a +1 strong reference or NULL if dead */
void* arc_load_weak(void** slot) {
    ObjHeader* h;
    arc_slot_lock(slot);
    h = (ObjHeader*)*slot;
    if (!h) {
        arc_slot_unlock(slot);
        return 0;
    }
    check_header("weak load", h, 0);
    if (IS_SHARED_RELAXED(h)) {
        for (;;) {
            intptr_t cur = atomic_load_explicit((_Atomic intptr_t*)&h->strong, memory_order_acquire);
            /* Reject dead objects (<= 0) and finalising objects (>= ARC_FINALISE_BIAS). */
            if (cur <= 0 || cur >= ARC_FINALISE_BIAS) {
                arc_slot_unlock(slot);
                return 0;
            }
            if (atomic_compare_exchange_weak_explicit(
                    (_Atomic intptr_t*)&h->strong, &cur, cur + 1,
                    memory_order_acq_rel, memory_order_relaxed)) {
                ARC_ACCOUNT(arc_inc(&g_shared_retain));
                ARC_ACCOUNT(arc_inc(&g_retain));
                arc_slot_unlock(slot);
                return h;
            }
        }
    }
    /* Confined fast path. */
    if (h->strong <= 0 || h->strong >= ARC_FINALISE_BIAS || (h->weak & ARC_FLAG_FINALISING)) {
        arc_slot_unlock(slot);
        return 0;
    }
    h->strong++;
    ARC_ACCOUNT(arc_inc(&g_retain));
    arc_slot_unlock(slot);
    return h;
}

/* ---- delegates -------------------------------------------------------- */
/* A delegate is an immutable list of nodes. Each node has the layout the
   emitter gives a delegate type: the target at offset 24, the function at 32,
   and the next node at 40. A node is never changed after it is built, so a
   list can share its tail with another list. Combining and removing build new
   lists and leave the old ones alone. Every function here returns an owned (+1)
   reference, or null for an empty list. */
typedef struct DelegateNode {
    ObjHeader            header;
    void*                target;   /* owned (+1) reference, or null for a static method */
    intptr_t             function;
    struct DelegateNode* next;     /* owned (+1) reference */
} DelegateNode;

static DelegateNode** delegate_nodes(DelegateNode* list, size_t* count) {
    size_t n = 0, i = 0;
    DelegateNode* node;
    DelegateNode** nodes;
    for (node = list; node; node = node->next) n++;
    nodes = (DelegateNode**)malloc((n ? n : 1) * sizeof(DelegateNode*));
    if (!nodes) {
        fprintf(stderr, "OutOfMemoryException: cannot read an invocation list\n");
        exit(70);
    }
    for (node = list; node; node = node->next) nodes[i++] = node;
    *count = n;
    return nodes;
}

/* Copies nodes[0..count) in front of tail, which is an owned reference that
   the new list takes over. */
static DelegateNode* delegate_copy_onto(DelegateNode** nodes, size_t count, DelegateNode* tail) {
    while (count > 0) {
        DelegateNode* source = nodes[--count];
        DelegateNode* copy = (DelegateNode*)arc_alloc(source->header.type, 0);
        arc_retain(source->target);
        copy->target = source->target;
        copy->function = source->function;
        copy->next = tail;
        tail = copy;
    }
    return tail;
}

#define ARC_SLOT_LOCAL_FUNCTION_CAPTURE 1

static int delegate_same_node(const DelegateNode* a, const DelegateNode* b) {
    if (a->function != b->function) return 0;
    if (a->target == b->target) return 1;
    if (!a->target || !b->target) return 0;

    /* Separate conversions can build separate environments for the same
       local function. The captured cells and receiver identify the target. */
    TypeInfo* type = ((ObjHeader*)a->target)->type;
    if (type != ((ObjHeader*)b->target)->type || type->slotCount == 0 ||
        !(type->slots[0].flags & ARC_SLOT_LOCAL_FUNCTION_CAPTURE)) return 0;
    for (intptr_t i = 0; i < type->slotCount; i++) {
        intptr_t offset = type->slots[i].offset;
        if (*(void**)((char*)a->target + offset) != *(void**)((char*)b->target + offset)) return 0;
    }
    return 1;
}

void* arc_delegate_combine(void* first, void* second) {
    size_t count;
    DelegateNode** nodes;
    DelegateNode* result;
    if (!first) { arc_retain(second); return second; }
    if (!second) { arc_retain(first); return first; }
    nodes = delegate_nodes((DelegateNode*)first, &count);
    arc_retain(second);
    result = delegate_copy_onto(nodes, count, (DelegateNode*)second);
    free(nodes);
    return result;
}

/* Removes the last occurrence of the value's list from the source's list. A
   source that does not contain it is returned as it is. */
void* arc_delegate_remove(void* source, void* value) {
    size_t sourceCount, valueCount, start, k;
    DelegateNode** sourceNodes;
    DelegateNode** valueNodes;
    DelegateNode* tail;
    DelegateNode* result;
    int found = 0;
    if (!source || !value) { arc_retain(source); return source; }
    sourceNodes = delegate_nodes((DelegateNode*)source, &sourceCount);
    valueNodes = delegate_nodes((DelegateNode*)value, &valueCount);
    start = valueCount <= sourceCount ? sourceCount - valueCount + 1 : 0;
    while (!found && start > 0) {
        start--;
        found = 1;
        for (k = 0; k < valueCount && found; k++) {
            found = delegate_same_node(sourceNodes[start + k], valueNodes[k]);
        }
    }
    if (!found) {
        arc_retain(source);
        result = (DelegateNode*)source;
    } else {
        /* The nodes after the removed run are untouched, so the new list shares them. */
        tail = start + valueCount < sourceCount ? sourceNodes[start + valueCount] : 0;
        arc_retain(tail);
        result = delegate_copy_onto(sourceNodes, start, tail);
    }
    free(sourceNodes);
    free(valueNodes);
    return result;
}

int arc_delegate_equal(void* a, void* b) {
    DelegateNode* x = (DelegateNode*)a;
    DelegateNode* y = (DelegateNode*)b;
    while (x && y) {
        if (x == y) return 1;
        if (!delegate_same_node(x, y)) return 0;
        x = x->next;
        y = y->next;
    }
    return x == y;
}

/* ---- arrays ---------------------------------------------------------- */
enum { ARC_ARRAY_IDENTITY_OFFSET = 40, ARC_ARRAY_ELEMENTS_OFFSET = 48 };
static void arc_array_ref_deinit(void* p) {
    intptr_t len = *(intptr_t*)((char*)p + 24);
    void** elems = (void**)((char*)p + ARC_ARRAY_ELEMENTS_OFFSET);
    for (intptr_t i = 0; i < len; i++)
        if (elems[i]) arc_release(elems[i]);
}
static void arc_array_val_deinit(void* p) { (void)p; }

static TypeInfo* arc_array_elem_type(void* p);

static intptr_t arc_struct_stride(TypeInfo* elem) {
    return elem->instanceSize > 8 ? elem->instanceSize : 8;
}

static void arc_array_struct_deinit(void* p) {
    TypeInfo* elem = arc_array_elem_type(p);
    if (!elem->deinit) return;
    intptr_t stride = arc_struct_stride(elem);
    intptr_t length = *(intptr_t*)((char*)p + 24);
    char* elements = (char*)p + ARC_ARRAY_ELEMENTS_OFFSET;
    for (intptr_t i = 0; i < length; i++) {
        elem->deinit(elements + i * stride);
    }
}

static TypeInfo arc_array_ref_ti = { "<ref[]>", 0, arc_array_ref_deinit, 0, 0, 0, 0 };
static TypeInfo arc_array_val_ti = { "<val[]>", 0, arc_array_val_deinit, 0, 0, 0, 0 };
static TypeInfo arc_array_struct_ti = { "<struct[]>", 0, arc_array_struct_deinit, 0, 0, 0, 0 };

enum { ARC_ARRAY_VALUE, ARC_ARRAY_REFERENCE, ARC_ARRAY_STRUCT };

/* A negative length raises OverflowException, as .NET does, and returns null.
   The compiled code checks arc_exception afterwards. A length whose byte size
   does not fit in intptr_t would wrap to a small block, so it ends the program
   like any other failed allocation. */
void* arc_array_new(intptr_t length, int elementKind, TypeInfo* elemType, const void* identity, const char* site) {
    intptr_t stride = elementKind == ARC_ARRAY_STRUCT ? arc_struct_stride(elemType) : 8;
    ObjHeader* h;
    if (length < 0) {
        arc_raise(ARC_EXC_OVERFLOW, "Arithmetic operation resulted in an overflow.");
        return 0;
    }
    if (length > (INTPTR_MAX - ARC_ARRAY_ELEMENTS_OFFSET) / stride) {
        fprintf(stderr, "OutOfMemoryException: array is too large\n");
        exit(70);
    }
    h = (ObjHeader*)arc_zalloc((size_t)(ARC_ARRAY_ELEMENTS_OFFSET + stride * length), "an array");
    h->strong = 1; h->weak = 1;
    h->type = elementKind == ARC_ARRAY_STRUCT ? &arc_array_struct_ti
        : elementKind == ARC_ARRAY_REFERENCE ? &arc_array_ref_ti : &arc_array_val_ti;
    *(intptr_t*)((char*)h + 24) = length;
    *(TypeInfo**)((char*)h + 32) = elemType;
    *(const void**)((char*)h + ARC_ARRAY_IDENTITY_OFFSET) = identity;
    ARC_ACCOUNT(g_alloc++);
    track(h, site);
    return h;
}
intptr_t arc_array_length(void* p) { return p ? *(intptr_t*)((char*)p + 24) : 0; }
static TypeInfo* arc_array_elem_type(void* p) { return p ? *(TypeInfo**)((char*)p + 32) : 0; }

void* arc_array_slice_new(void* source, intptr_t length, const char* site) {
    TypeInfo* arrayType = ((ObjHeader*)source)->type;
    int kind = arrayType == &arc_array_struct_ti ? ARC_ARRAY_STRUCT
        : arrayType == &arc_array_ref_ti ? ARC_ARRAY_REFERENCE : ARC_ARRAY_VALUE;
    const void* identity = *(const void**)((char*)source + ARC_ARRAY_IDENTITY_OFFSET);
    return arc_array_new(length, kind, arc_array_elem_type(source), identity, site);
}

/* Raises NullReferenceException or IndexOutOfRangeException and returns 0 when
   the access is not valid. The compiled code checks arc_exception afterwards. */
static int arc_in_bounds(void* arr, intptr_t i) {
    if (!arr) {
        arc_raise(ARC_EXC_NULL_REFERENCE, "Object reference not set to an instance of an object.");
        return 0;
    }
    if (i < 0 || i >= arc_array_length(arr)) {
        arc_raise(ARC_EXC_INDEX_OUT_OF_RANGE, "Index was outside the bounds of the array.");
        return 0;
    }
    return 1;
}

intptr_t arc_stack_array_size(intptr_t length, intptr_t stride) {
    if (length < 0) {
        arc_raise(ARC_EXC_OVERFLOW, "Arithmetic operation resulted in an overflow.");
        return 0;
    }
    if (length > (INTPTR_MAX - ARC_ARRAY_ELEMENTS_OFFSET) / stride) {
        fprintf(stderr, "OutOfMemoryException: stack array is too large\n");
        exit(70);
    }
    return ARC_ARRAY_ELEMENTS_OFFSET + length * stride;
}

void arc_stack_array_init(void* storage, intptr_t size, intptr_t length, const void* identity) {
    ObjHeader* h = (ObjHeader*)storage;
    memset(storage, 0, (size_t)size);
    h->strong = 1;
    h->weak = 1;
    h->type = &arc_stack_array_ti;
    *(intptr_t*)((char*)h + 24) = length;
    *(const void**)((char*)h + ARC_ARRAY_IDENTITY_OFFSET) = identity;
}

void arc_array_require_exact_type(void* arr, const void* identity) {
    if (arr && *(const void**)((char*)arr + ARC_ARRAY_IDENTITY_OFFSET) != identity) {
        arc_raise(ARC_EXC_ARRAY_TYPE_MISMATCH, "Array element type does not match the view element type.");
    }
}

void arc_bounds_check(void* arr, intptr_t i) {
    arc_in_bounds(arr, i);
}

void arc_array_store_check(void* arr, intptr_t i, void* value) {
    TypeInfo* elem;
    if (!arc_in_bounds(arr, i)) return;
    elem = arc_array_elem_type(arr);
    if (!value || !elem) return;
    if (!arc_is_instance(value, elem)) {
        arc_raise(ARC_EXC_ARRAY_TYPE_MISMATCH,
                  "Attempted to access an element as a type incompatible with the array.");
    }
}

// Objects do not move, so the address identifies an object for its lifetime.
// The shifts drop low bits, which vary little between allocations.
int arc_identity_hash(void* p) {
    uintptr_t address = (uintptr_t)p;
    return (int)((address >> 4) ^ (address >> 32));
}

/* The driver gives Clang one runtime source. Including these implementations
   here lets them share private helpers without exporting new runtime symbols. */
#include "arc_decimal.inc"
#include "arc_strings.inc"
#include "arc_io.inc"
#include "arc_time.inc"
#include "arc_math.inc"

/* ---- WeakReference<T> ----------------------------------------------- */
/* A small ARC object whose single 8-byte slot (offset 24) holds a weak ref. */
void arc_weakref_deinit(void* p) {
    void** slot = (void**)((char*)p + 24);
    arc_store_weak(slot, 0);           /* weak-release the target */
}
static TypeInfo arc_weakref_ti = { "WeakReference", 32, arc_weakref_deinit, 0, 0, 0, 0 };

void* arc_weakref_new(void* target, const char* site, TypeInfo* type) {
    ObjHeader* h = (ObjHeader*)arc_zalloc(32, "a weak reference");
    h->strong = 1; h->weak = 1; h->type = type ? type : &arc_weakref_ti;
    void** slot = (void**)((char*)h + 24);
    arc_store_weak(slot, target);      /* weak-retain target */
    ARC_ACCOUNT(g_alloc++);
    track(h, site);
    return h;
}

/* ---- reflection ------------------------------------------------------ */

typedef struct ArcMember {
    const char* name;
    ArcReflection* declaringType;
    ArcReflection* valueType;
    int32_t isStatic;
} ArcMember;

struct ArcReflection {
    const char* name;
    ArcReflection* base;
    const ArcMember* fields;
    intptr_t fieldCount;
    const ArcMember* methods;
    intptr_t methodCount;
    void* cachedType;
    ArcReflection* nextCached;
};

static ArcReflection* arc_reflection_cache;
static atomic_flag arc_reflection_lock = ATOMIC_FLAG_INIT;

void* arc_reflect_type(ArcReflection* descriptor, TypeInfo* type) {
    if (!descriptor) return NULL;
    while (atomic_flag_test_and_set_explicit(&arc_reflection_lock, memory_order_acquire)) {}
    if (!descriptor->cachedType) {
        void* value = arc_alloc(type, "<reflection>");
        *(ArcReflection**)((char*)value + 24) = descriptor;
        /* Type descriptors are process-wide and can be read by any worker. */
        arc_publish(value);
        descriptor->cachedType = value;
        descriptor->nextCached = arc_reflection_cache;
        arc_reflection_cache = descriptor;
    }
    void* result = descriptor->cachedType;
    arc_retain(result);
    atomic_flag_clear_explicit(&arc_reflection_lock, memory_order_release);
    return result;
}

void arc_reflect_clear(void) {
    while (arc_reflection_cache) {
        ArcReflection* descriptor = arc_reflection_cache;
        arc_reflection_cache = descriptor->nextCached;
        descriptor->nextCached = NULL;
        arc_assign_take(&descriptor->cachedType, NULL);
    }
}

void* arc_reflect_get_type(void* value, ArcReflection* stringType, TypeInfo* type) {
    TypeInfo* actual = ((ObjHeader*)value)->type;
    ArcReflection* descriptor = actual->reflection;
    if (actual == &arc_str_ti) {
        descriptor = stringType;
    } else if (actual == &arc_array_ref_ti || actual == &arc_array_val_ti || actual == &arc_array_struct_ti) {
        descriptor = (ArcReflection*)*(const void**)((char*)value + ARC_ARRAY_IDENTITY_OFFSET);
    }
    return arc_reflect_type(descriptor, type);
}

static ArcReflection* arc_reflected_type(void* value) {
    return *(ArcReflection**)((char*)value + 24);
}

static const ArcMember* arc_reflected_member(void* value) {
    return *(const ArcMember**)((char*)value + 24);
}

static void* arc_reflected_name(const char* name) {
    return arc_str_new(name, (intptr_t)strlen(name), "<reflection>");
}

void* arc_reflect_type_name(void* value) {
    return arc_reflected_name(arc_reflected_type(value)->name);
}

void* arc_reflect_base(void* value, TypeInfo* type) {
    return arc_reflect_type(arc_reflected_type(value)->base, type);
}

void* arc_reflect_members(void* value, TypeInfo* memberType, const void* identity, int methods) {
    ArcReflection* descriptor = arc_reflected_type(value);
    const ArcMember* members = methods ? descriptor->methods : descriptor->fields;
    intptr_t count = methods ? descriptor->methodCount : descriptor->fieldCount;
    void* array = arc_array_new(count, ARC_ARRAY_REFERENCE, memberType, identity, "<reflection>");
    void** elements = (void**)((char*)array + ARC_ARRAY_ELEMENTS_OFFSET);
    for (intptr_t i = 0; i < count; i++) {
        void* member = arc_alloc(memberType, "<reflection>");
        *(const ArcMember**)((char*)member + 24) = &members[i];
        elements[i] = member;
    }
    return array;
}

void* arc_reflect_member_name(void* value) {
    return arc_reflected_name(arc_reflected_member(value)->name);
}

void* arc_reflect_member_type(void* value, TypeInfo* type, int declaring) {
    const ArcMember* member = arc_reflected_member(value);
    return arc_reflect_type(declaring ? member->declaringType : member->valueType, type);
}

int arc_reflect_member_static(void* value) {
    return arc_reflected_member(value)->isStatic;
}
void* arc_weakref_try_get(void* wr) {
    if (!wr) return 0;
    check_header("weak load", (ObjHeader*)wr, 1);
    void** slot = (void**)((char*)wr + 24);
    return arc_load_weak(slot);        /* +1 strong, or NULL if target died */
}
int arc_is_instance(void* obj, TypeInfo* target) {
    if (!obj || !target) return 0;
    TypeInfo* cur = ((ObjHeader*)obj)->type;
    while (cur) {
        if (cur == target) return 1;
        cur = cur->base;
    }
    return 0;
}
int arc_has_interface(void* obj, intptr_t slot) {
    if (!obj || slot < 0) return 0;
    TypeInfo* type = ((ObjHeader*)obj)->type;
    return type && slot < type->itableLen && type->itable[slot] != NULL;
}
#include "arc_publish.inc"
#include "arc_threads.inc"
#include "arc_async_io.inc"
#include "arc_net.inc"
#include "arc_tls.inc"

void arc_weakref_set(void* wr, void* target) {
    if (!wr) return;
    void** slot = (void**)((char*)wr + 24);
    arc_store_weak_container(wr, slot, target);
}

#ifdef ARC_VERIFY
/* ---- leak report (ARC_LEAKS=1) --------------------------------------- */
/* Reads the strong graph and prints it. Does not retain, release, or free. */

typedef struct LeakObj {
    ObjHeader* obj;
    const char* site;
    int from_root;
    int color;
} LeakObj;

/* One object on the cycle search path. Its children occupy
   children[start, end), and next is the first one not yet visited. */
typedef struct LeakFrame {
    int    node;
    size_t start;
    size_t next;
    size_t end;
} LeakFrame;

/* The walks use explicit stacks, so a long chain of survivors cannot
   overflow the C stack. */
typedef struct LeakWalk {
    LeakObj* objs;
    int n;
    int* stack;          /* the cycle search path, or the marking work list */
    int top;
    LeakFrame* frames;
    int* children;
    size_t child_len;
    size_t child_cap;
    int incomplete;      /* an edge was skipped because memory ran out */
    char** seen;
    int seen_count;
} LeakWalk;

static const char* leak_type_name(ObjHeader* h) {
    if (h->type && h->type->name && h->type->name[0]) return h->type->name;
    return "?";
}

/* The survivor's position in the report, or -1 for an object that is not one. */
static int leak_find(void* p) {
    ArcRec* r = rec_find(p);
    return r ? r->leak_index : -1;
}

static void leak_each(ObjHeader* h, void (*fn)(void*, void*), void* ctx);

static void leak_slots(char* base, ArcSlot* slots, intptr_t n, void (*fn)(void*, void*), void* ctx) {
    intptr_t i;
    if (!slots) return;
    for (i = 0; i < n; i++) {
        ArcSlot* s = &slots[i];
        if (s->kind == 1) {
            void* p = *(void**)(base + s->offset);
            if (p) fn(p, ctx);
        } else if (s->kind == 2 && s->nested) {
            leak_slots(base + s->offset, s->nested->slots, s->nested->slotCount, fn, ctx);
        }
    }
}

static void leak_each(ObjHeader* h, void (*fn)(void*, void*), void* ctx) {
    TypeInfo* t;
    if (!h) return;
    t = h->type;
    if (!t) return;
    if (t == &arc_array_ref_ti) {
        intptr_t len = *(intptr_t*)((char*)h + 24);
        void** elems = (void**)((char*)h + ARC_ARRAY_ELEMENTS_OFFSET);
        intptr_t i;
        for (i = 0; i < len; i++) {
            if (elems[i]) fn(elems[i], ctx);
        }
        return;
    }
    if (t == &arc_array_struct_ti) {
        TypeInfo* elem = arc_array_elem_type(h);
        intptr_t stride = arc_struct_stride(elem);
        intptr_t length = arc_array_length(h);
        char* elements = (char*)h + ARC_ARRAY_ELEMENTS_OFFSET;
        for (intptr_t i = 0; i < length; i++) {
            leak_slots(elements + i * stride, elem->slots, elem->slotCount, fn, ctx);
        }
        return;
    }
    leak_slots((char*)h, t->slots, t->slotCount, fn, ctx);
}

/* Each survivor is marked before it is pushed, so the work list never holds
   more than n entries. */
static void leak_mark_push(void* p, void* ctx) {
    LeakWalk* w = (LeakWalk*)ctx;
    int i = leak_find(p);
    if (i < 0 || w->objs[i].from_root) return;
    w->objs[i].from_root = 1;
    w->stack[w->top++] = i;
}

static void leak_mark_root(LeakWalk* w, void* root) {
    leak_mark_push(root, w);
    while (w->top > 0) {
        int u = w->stack[--w->top];
        leak_each(w->objs[u].obj, leak_mark_push, w);
    }
}

static int leak_seen(LeakWalk* w, const char* key) {
    int i;
    for (i = 0; i < w->seen_count; i++) {
        if (strcmp(w->seen[i], key) == 0) return 1;
    }
    return 0;
}

static void leak_report_cycle(LeakWalk* w, int back) {
    int start, len, best, i;
    int* path;
    char* key;
    size_t used, cap;
    for (start = 0; start < w->top; start++) {
        if (w->stack[start] == back) break;
    }
    if (start == w->top) return;
    len = w->top - start;
    path = (int*)malloc((size_t)len * sizeof(int));
    if (!path) return;
    best = 0;
    for (i = 0; i < len; i++) {
        path[i] = w->stack[start + i];
        if ((uintptr_t)w->objs[path[i]].obj < (uintptr_t)w->objs[path[best]].obj) best = i;
    }
    cap = (size_t)len * 24 + 1;
    key = (char*)malloc(cap);
    if (!key) {
        free(path);
        return;
    }
    key[0] = 0;
    used = 0;
    for (i = 0; i < len; i++) {
        int idx = path[(best + i) % len];
        char buf[32];
        int n = snprintf(buf, sizeof buf, "%s%llx", i ? "," : "",
                         (unsigned long long)(uintptr_t)w->objs[idx].obj);
        if (n < 0 || used + (size_t)n >= cap) break;
        memcpy(key + used, buf, (size_t)n);
        used += (size_t)n;
        key[used] = 0;
    }
    if (!leak_seen(w, key)) {
        char** grown = (char**)realloc(w->seen, (size_t)(w->seen_count + 1) * sizeof(char*));
        if (grown) {
            w->seen = grown;
            w->seen[w->seen_count++] = key;
            key = 0;
        }
        fprintf(stderr, "[arc] cycle ");
        for (i = 0; i < len; i++) {
            int idx = path[(best + i) % len];
            if (i) fprintf(stderr, " -> ");
            fprintf(stderr, "%s", leak_type_name(w->objs[idx].obj));
        }
        fprintf(stderr, " -> %s\n", leak_type_name(w->objs[path[best]].obj));
    }
    free(key);
    free(path);
}

static void leak_collect(void* p, void* ctx) {
    LeakWalk* w = (LeakWalk*)ctx;
    int j = leak_find(p);
    if (j < 0 || w->objs[j].from_root) return;
    if (w->child_len == w->child_cap) {
        size_t cap = w->child_cap ? w->child_cap * 2 : 256;
        int* grown = (int*)realloc(w->children, cap * sizeof(int));
        if (!grown) {
            w->incomplete = 1;
            return;
        }
        w->children = grown;
        w->child_cap = cap;
    }
    w->children[w->child_len++] = j;
}

/* Each survivor is entered once, so the path never holds more than n frames. */
static void leak_enter(LeakWalk* w, int u) {
    LeakFrame* f = &w->frames[w->top];
    w->objs[u].color = 1;
    w->stack[w->top++] = u;
    f->node = u;
    f->start = w->child_len;
    leak_each(w->objs[u].obj, leak_collect, w);
    f->next = f->start;
    f->end = w->child_len;
}

/* Visits children in field order and reports a back edge to a node on the
   path, which is the order and the result of a recursive search. */
static void leak_dfs(LeakWalk* w, int u) {
    leak_enter(w, u);
    while (w->top > 0) {
        LeakFrame* f = &w->frames[w->top - 1];
        if (f->next < f->end) {
            int j = w->children[f->next++];
            if (w->objs[j].color == 1) {
                leak_report_cycle(w, j);
            } else if (w->objs[j].color == 0) {
                leak_enter(w, j);
            }
        } else {
            w->objs[f->node].color = 2;
            w->child_len = f->start;
            w->top--;
        }
    }
}

static int leak_cmp(const void* a, const void* b) {
    const LeakObj* x = (const LeakObj*)a;
    const LeakObj* y = (const LeakObj*)b;
    int c = strcmp(leak_type_name(x->obj), leak_type_name(y->obj));
    if (c != 0) return c;
    c = strcmp(x->site ? x->site : "", y->site ? y->site : "");
    if (c != 0) return c;
    if ((uintptr_t)x->obj < (uintptr_t)y->obj) return -1;
    if ((uintptr_t)x->obj > (uintptr_t)y->obj) return 1;
    return 0;
}

static void arc_report_leaks(void) {
    int n = 0, i;
    size_t b;
    ArcRec* r;
    LeakObj* objs;
    LeakWalk walk;
    for (b = 0; b < g_rec_capacity; b++) {
        for (r = g_rec_buckets[b]; r; r = r->next) {
            r->leak_index = -1;
            if (r->obj && r->obj->strong > 0) n++;
        }
    }
    if (n == 0) return;
    objs = (LeakObj*)calloc((size_t)n, sizeof(LeakObj));
    if (!objs) {
        fprintf(stderr, "[arc] leak detector could not allocate its report\n");
        return;
    }
    i = 0;
    for (b = 0; b < g_rec_capacity; b++) {
        for (r = g_rec_buckets[b]; r; r = r->next) {
            if (r->obj && r->obj->strong > 0) {
                objs[i].obj = r->obj;
                objs[i].site = r->site ? r->site : "-";
                i++;
            }
        }
    }
    n = i;
    qsort(objs, (size_t)n, sizeof(LeakObj), leak_cmp);
    for (i = 0; i < n; i++) {
        rec_find(objs[i].obj)->leak_index = i;
    }
    memset(&walk, 0, sizeof walk);
    walk.objs = objs;
    walk.n = n;
    walk.stack = (int*)calloc((size_t)n, sizeof(int));
    walk.frames = (LeakFrame*)calloc((size_t)n, sizeof(LeakFrame));
    if (!walk.stack || !walk.frames) {
        fprintf(stderr, "[arc] leak detector could not allocate its report\n");
        free(walk.stack);
        free(walk.frames);
        free(objs);
        return;
    }
    if (g_roots) {
        for (i = 0; i < g_root_count; i++) {
            void* root = g_roots[i] ? *g_roots[i] : 0;
            if (root) leak_mark_root(&walk, root);
        }
    }
    for (i = 0; i < n; i++) {
        ObjHeader* h = objs[i].obj;
        fprintf(stderr,
                "[arc] survivor addr=%p type=%s strong=%lld weak=%lld site=%s root=%s\n",
                (void*)h, leak_type_name(h), (long long)h->strong, (long long)WEAK_COUNT(h),
                objs[i].site, objs[i].from_root ? "static" : "unreachable");
        r = rec_find(h);
        if (r->depth > 0) {
            unsigned frame;
            fprintf(stderr, "[arc] allocation stack: %s", r->methods[0]);
            for (frame = 1; frame < r->depth; frame++) {
                fprintf(stderr, " <- %s", r->methods[frame]);
            }
            fprintf(stderr, "%s\n", r->stack_truncated ? " <- ..." : "");
        }
    }
    for (i = 0; i < n; i++) {
        if (!objs[i].from_root && objs[i].color == 0) leak_dfs(&walk, i);
    }
    if (walk.incomplete) {
        fprintf(stderr, "[arc] leak detector ran out of memory; the cycle list is incomplete\n");
    }
    for (i = 0; i < walk.seen_count; i++) free(walk.seen[i]);
    free(walk.seen);
    free(walk.children);
    free(walk.frames);
    free(walk.stack);
    free(objs);
}
#endif
