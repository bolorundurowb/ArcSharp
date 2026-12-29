/* Native staging records are protected by the scheduler mutex. Workers never
 * access managed objects. A record remains allocated until the scheduler
 * consumes its terminal result. */
typedef struct ArcIoRequest {
    struct ArcIoRequest* next;
    int64_t handle;
    int32_t kind, count, state, result, error;
    unsigned char bytes[];
} ArcIoRequest;

static ArcIoRequest* io_head;
static ArcIoRequest* io_tail;
static arc_cond_t io_cv = ARC_COND_INIT;
static arc_thread_t io_workers[2];
static int io_started, io_stopping, io_count;
#ifdef ARC_VERIFY
/* A fixture can hold the first requests until three submissions have occurred.
 * The gate is released during stop as well, so failed tests can terminate. */
static int io_test_gate;
#endif

#ifdef _WIN32
static DWORD WINAPI arc_io_worker(void* unused)
#else
static void* arc_io_worker(void* unused)
#endif
{
    (void)unused;
    arc_sched_lock();
    for (;;) {
        while (!io_stopping && (!io_head
#ifdef ARC_VERIFY
                || io_test_gate > 0
#endif
                ))
            arc_cond_wait(&io_cv, &g_sched_mutex);
        if (!io_head) break;
        ArcIoRequest* r = io_head;
        io_head = r->next;
        if (!io_head) io_tail = NULL;
        r->state = 1;
        arc_sched_unlock();
        int n = 0;
        if (r->kind == 0) {
#ifdef _WIN32
            n = _read((int)r->handle, r->bytes, r->count);
#else
            n = (int)read((int)r->handle, r->bytes, r->count);
#endif
        } else if (r->kind == 1) {
            while (n < r->count) {
#ifdef _WIN32
                int written = _write((int)r->handle, r->bytes + n, r->count - n);
#else
                int written = (int)write((int)r->handle, r->bytes + n, r->count - n);
#endif
                if (written <= 0) { n = -1; break; }
                n += written;
            }
        }
        int error = n < 0 ? arc_io_map_errno(errno) : 0;
        arc_sched_lock();
        r->result = n;
        r->error = error;
        r->state = 2;
        arc_sched_notify_all();
    }
    arc_sched_unlock();
    return 0;
}

int64_t arc_io_submit(int64_t handle, void* array, int32_t offset, int32_t count, int32_t kind) {
    if (io_stopping || io_count >= 64 || kind < 0 || kind > 2) return 0;
    /* Flush is an ordered queue operation without a byte buffer. */
    if (kind == 2) {
        if (offset != 0 || count != 0) return 0;
    } else if (!arc_byte_range_valid(array, offset, count)) {
        return 0;
    }
    if (!io_started) {
#ifdef ARC_VERIFY
        if (getenv("ARC_IO_TEST_GATE")) io_test_gate = 3;
#endif
        for (int i = 0; i < 2; i++) {
#ifdef _WIN32
            io_workers[i] = CreateThread(NULL, 0, arc_io_worker, NULL, 0, NULL);
            if (!io_workers[i]) abort();
#else
            if (pthread_create(&io_workers[i], NULL, arc_io_worker, NULL)) abort();
#endif
        }
        io_started = 1;
    }
    ArcIoRequest* r = calloc(1, sizeof(*r) + (size_t)count);
    if (!r) return 0;
    r->handle = handle;
    r->kind = kind;
    r->count = count;
    if (kind == 1) {
        const uint64_t* slots = (const uint64_t*)((char*)array + ARC_ARRAY_ELEMENTS_OFFSET);
        for (int i = 0; i < count; i++) r->bytes[i] = (unsigned char)slots[offset + i];
    }
    if (io_tail) io_tail->next = r;
    else io_head = r;
    io_tail = r;
    io_count++;
#ifdef ARC_VERIFY
    if (io_test_gate > 0) io_test_gate--;
#endif
    arc_cond_broadcast(&io_cv);
    return (int64_t)(intptr_t)r;
}

void arc_io_cancel(int64_t id) {
    ArcIoRequest* r = (ArcIoRequest*)(intptr_t)id;
    if (r->state != 0) return;
    ArcIoRequest* prev = NULL;
    for (ArcIoRequest* p = io_head; p; p = p->next) {
        if (p == r) {
            if (prev) prev->next = p->next;
            else io_head = p->next;
            if (io_tail == p) io_tail = prev;
            r->state = 2;
            r->error = -1;
            arc_sched_notify_all();
            return;
        }
        prev = p;
    }
}

int32_t arc_io_status(int64_t id) {
    ArcIoRequest* r = (ArcIoRequest*)(intptr_t)id;
    return r->state == 2 ? r->error : -2;
}

int32_t arc_io_finish(int64_t id, void* array, int32_t offset) {
    ArcIoRequest* r = (ArcIoRequest*)(intptr_t)id;
    int result = r->result;
    if (r->kind == 0 && result > 0) {
        uint64_t* slots = (uint64_t*)((char*)array + ARC_ARRAY_ELEMENTS_OFFSET);
        for (int i = 0; i < result; i++) slots[offset + i] = r->bytes[i];
    }
    free(r);
    io_count--;
    return result;
}

void arc_io_stop(void) {
    io_stopping = 1;
    while (io_head) arc_io_cancel((int64_t)(intptr_t)io_head);
    arc_cond_broadcast(&io_cv);
    arc_sched_unlock();
    if (io_started) {
        for (int i = 0; i < 2; i++) {
#ifdef _WIN32
            WaitForSingleObject(io_workers[i], INFINITE);
            CloseHandle(io_workers[i]);
#else
            pthread_join(io_workers[i], NULL);
#endif
        }
    }
    arc_sched_lock();
    io_started = 0;
    io_stopping = 0;
#ifdef ARC_VERIFY
    io_test_gate = 0;
#endif
}
