/* M17.3: Portable native worker pool and task-scheduler synchronisation.
 *
 * Workers are lazily started on the first arc_worker_enqueue call, so
 * single-threaded programs spawn no OS threads and pay no synchronisation cost.
 * Each worker has its own _Thread_local pending exception (arc_exception) and
 * its own _Thread_local destruction worklist (g_pending).
 */

#ifdef _WIN32
#include <windows.h>
typedef HANDLE arc_thread_t;
typedef SRWLOCK arc_mutex_t;
typedef CONDITION_VARIABLE arc_cond_t;
#define ARC_MUTEX_INIT SRWLOCK_INIT
#define ARC_COND_INIT  CONDITION_VARIABLE_INIT
static void arc_mutex_lock(arc_mutex_t* m)   { AcquireSRWLockExclusive(m); }
static void arc_mutex_unlock(arc_mutex_t* m) { ReleaseSRWLockExclusive(m); }
static void arc_cond_wait(arc_cond_t* c, arc_mutex_t* m) { SleepConditionVariableSRW(c, m, INFINITE, 0); }
static void arc_cond_signal(arc_cond_t* c)    { WakeConditionVariable(c); }
static void arc_cond_broadcast(arc_cond_t* c) { WakeAllConditionVariable(c); }
#else
#include <pthread.h>
#include <time.h>
typedef pthread_t arc_thread_t;
typedef pthread_mutex_t arc_mutex_t;
typedef pthread_cond_t arc_cond_t;
#define ARC_MUTEX_INIT PTHREAD_MUTEX_INITIALIZER
#define ARC_COND_INIT  PTHREAD_COND_INITIALIZER
static void arc_mutex_lock(arc_mutex_t* m)   { pthread_mutex_lock(m); }
static void arc_mutex_unlock(arc_mutex_t* m) { pthread_mutex_unlock(m); }
static void arc_cond_wait(arc_cond_t* c, arc_mutex_t* m) { pthread_cond_wait(c, m); }
static void arc_cond_signal(arc_cond_t* c)    { pthread_cond_signal(c); }
static void arc_cond_broadcast(arc_cond_t* c) { pthread_cond_broadcast(c); }
#endif

#define ARC_WORKER_COUNT 4

typedef struct ArcWorkItem {
    void* action;
    struct ArcWorkItem* next;
} ArcWorkItem;

static arc_mutex_t g_pool_mutex = ARC_MUTEX_INIT;
static arc_cond_t  g_pool_work_cv = ARC_COND_INIT;
static arc_cond_t  g_pool_idle_cv = ARC_COND_INIT;
static arc_thread_t g_workers[ARC_WORKER_COUNT];
static int g_pool_started = 0;
static int g_pool_shutdown = 0;
static ArcWorkItem* g_work_head = 0;
static ArcWorkItem* g_work_tail = 0;
static int64_t g_work_pending = 0;

static arc_mutex_t g_sched_mutex = ARC_MUTEX_INIT;
#if defined(_WIN32) || defined(__APPLE__)
static arc_cond_t g_sched_cv = ARC_COND_INIT;
#else
static arc_cond_t g_sched_cv;
static pthread_once_t g_sched_once = PTHREAD_ONCE_INIT;
static void arc_sched_init(void) {
    pthread_condattr_t attr;
    pthread_condattr_init(&attr);
    pthread_condattr_setclock(&attr, CLOCK_MONOTONIC);
    pthread_cond_init(&g_sched_cv, &attr);
    pthread_condattr_destroy(&attr);
}
#endif

void arc_sched_lock(void) {
#if !defined(_WIN32) && !defined(__APPLE__)
    pthread_once(&g_sched_once, arc_sched_init);
#endif
    arc_mutex_lock(&g_sched_mutex);
}

void arc_sched_unlock(void) {
    arc_mutex_unlock(&g_sched_mutex);
}

void arc_sched_wait(void) {
    arc_cond_wait(&g_sched_cv, &g_sched_mutex);
}

int64_t arc_sched_now_ms(void) {
#ifdef _WIN32
    return (int64_t)GetTickCount64();
#else
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC, &now);
    return (int64_t)now.tv_sec * 1000 + now.tv_nsec / 1000000;
#endif
}

/* The scheduler lock is held while deciding whether to wait. A condition
 * variable releases it atomically with entering the wait. */
void arc_sched_wait_ms(int64_t milliseconds) {
    if (milliseconds <= 0) return;
    /* Bound each native wait so platform timeout arguments cannot overflow. */
    if (milliseconds > INT32_MAX) milliseconds = INT32_MAX;
#ifdef _WIN32
    SleepConditionVariableSRW(&g_sched_cv, &g_sched_mutex, (DWORD)milliseconds, 0);
#elif defined(__APPLE__)
    struct timespec interval = { (time_t)(milliseconds / 1000), (long)(milliseconds % 1000) * 1000000L };
    pthread_cond_timedwait_relative_np(&g_sched_cv, &g_sched_mutex, &interval);
#else
    struct timespec deadline;
    clock_gettime(CLOCK_MONOTONIC, &deadline);
    deadline.tv_sec += (time_t)(milliseconds / 1000);
    deadline.tv_nsec += (long)(milliseconds % 1000) * 1000000L;
    if (deadline.tv_nsec >= 1000000000L) {
        deadline.tv_sec++;
        deadline.tv_nsec -= 1000000000L;
    }
    pthread_cond_timedwait(&g_sched_cv, &g_sched_mutex, &deadline);
#endif
}

void arc_sched_notify_all(void) {
    arc_cond_broadcast(&g_sched_cv);
}

int64_t arc_current_thread_id(void) {
#ifdef _WIN32
    return (int64_t)GetCurrentThreadId();
#elif defined(__APPLE__)
    uint64_t tid = 0;
    pthread_threadid_np(NULL, &tid);
    return (int64_t)tid;
#else
    return (int64_t)(uintptr_t)pthread_self();
#endif
}

int32_t arc_current_thread_id_i32(void) {
    uint64_t id = (uint64_t)arc_current_thread_id();
    int32_t folded = (int32_t)((id ^ (id >> 32)) & 0x7FFFFFFFU);
    return folded == 0 ? 1 : folded;
}

int32_t arc_atomic_add_i32(int32_t* loc, int32_t val) {
    return (int32_t)((uint32_t)atomic_fetch_add_explicit((_Atomic int32_t*)loc, val, memory_order_acq_rel) + (uint32_t)val);
}

int32_t arc_atomic_xchg_i32(int32_t* loc, int32_t val) {
    return atomic_exchange_explicit((_Atomic int32_t*)loc, val, memory_order_acq_rel);
}

int32_t arc_atomic_cas_i32(int32_t* loc, int32_t val, int32_t comparand) {
    int32_t expected = comparand;
    atomic_compare_exchange_strong_explicit(
        (_Atomic int32_t*)loc, &expected, val, memory_order_acq_rel, memory_order_acquire);
    return expected;
}

int64_t arc_atomic_add_i64(int64_t* loc, int64_t val) {
    return (int64_t)((uint64_t)atomic_fetch_add_explicit((_Atomic int64_t*)loc, val, memory_order_acq_rel) + (uint64_t)val);
}

int64_t arc_atomic_load_i64(int64_t* loc) {
    return atomic_load_explicit((_Atomic int64_t*)loc, memory_order_acquire);
}

int64_t arc_atomic_xchg_i64(int64_t* loc, int64_t val) {
    return atomic_exchange_explicit((_Atomic int64_t*)loc, val, memory_order_acq_rel);
}

int64_t arc_atomic_cas_i64(int64_t* loc, int64_t val, int64_t comparand) {
    int64_t expected = comparand;
    atomic_compare_exchange_strong_explicit(
        (_Atomic int64_t*)loc, &expected, val, memory_order_acq_rel, memory_order_acquire);
    return expected;
}

int32_t arc_atomic_load_i32(int32_t* loc) {
    return atomic_load_explicit((_Atomic int32_t*)loc, memory_order_acquire);
}

void arc_atomic_store_i32(int32_t* loc, int32_t val) {
    atomic_store_explicit((_Atomic int32_t*)loc, val, memory_order_release);
}

void arc_atomic_store_i64(int64_t* loc, int64_t val) {
    atomic_store_explicit((_Atomic int64_t*)loc, val, memory_order_release);
}

void* arc_atomic_load_ptr(void** loc) {
    arc_slot_lock(loc);
    void* value = *loc;
    if (value) arc_retain(value);
    arc_slot_unlock(loc);
    return value;
}

void arc_atomic_store_ptr(void** loc, void* val) {
    arc_publish(val);
    arc_slot_lock(loc);
    void* old = *loc;
    *loc = val;
    arc_slot_unlock(loc);
    if (old) arc_release(old);
}

typedef struct ArcMonitorWaiter {
    int signalled;
    struct ArcMonitorWaiter* next;
} ArcMonitorWaiter;

typedef struct ArcMonitorEntry {
    void* object;
    int64_t owner;
    int32_t count;
    ArcMonitorWaiter* waiters;
    arc_cond_t cond;
    struct ArcMonitorEntry* next;
} ArcMonitorEntry;

static arc_mutex_t g_monitor_mutex = ARC_MUTEX_INIT;
static ArcMonitorEntry* g_monitors[ARC_SLOT_LOCKS];

static int arc_cond_timedwait(arc_cond_t* cond, arc_mutex_t* mutex, int32_t milliseconds) {
#ifdef _WIN32
    return SleepConditionVariableSRW(cond, mutex, (DWORD)milliseconds, 0) ? 1 : 0;
#else
    struct timespec ts;
    clock_gettime(CLOCK_REALTIME, &ts);
    ts.tv_sec += milliseconds / 1000;
    ts.tv_nsec += (long)(milliseconds % 1000) * 1000000L;
    if (ts.tv_nsec >= 1000000000L) {
        ts.tv_sec += 1;
        ts.tv_nsec -= 1000000000L;
    }
    return pthread_cond_timedwait(cond, mutex, &ts) == 0 ? 1 : 0;
#endif
}

static ArcMonitorEntry* arc_monitor_find(void* object, int create) {
    ArcMonitorEntry** bucket = &g_monitors[arc_slot_stripe(object)];
    ArcMonitorEntry* entry = *bucket;
    while (entry) {
        if (entry->object == object) return entry;
        entry = entry->next;
    }
    if (!create) return NULL;
    entry = (ArcMonitorEntry*)arc_zalloc(sizeof(ArcMonitorEntry), "a monitor");
    entry->object = object;
#ifdef _WIN32
    InitializeConditionVariable(&entry->cond);
#else
    if (pthread_cond_init(&entry->cond, NULL) != 0) {
        fprintf(stderr, "RuntimeError: failed to initialise monitor condition variable\n");
        exit(70);
    }
#endif
    entry->next = *bucket;
    *bucket = entry;
    atomic_fetch_or_explicit((_Atomic intptr_t*)&((ObjHeader*)object)->weak,
        ARC_FLAG_MONITOR, memory_order_relaxed);
    return entry;
}

/* The object owns its monitor entry until destruction. Waiting calls pin
   the object, so no thread can be waiting when its last strong count drops. */
static void arc_monitor_forget(ObjHeader* h) {
    arc_mutex_lock(&g_monitor_mutex);
    ArcMonitorEntry** link = &g_monitors[arc_slot_stripe(h)];
    while (*link && (*link)->object != h) link = &(*link)->next;
    if (*link) {
        ArcMonitorEntry* entry = *link;
        *link = entry->next;
#ifndef _WIN32
        pthread_cond_destroy(&entry->cond);
#endif
        free(entry);
    }
    arc_mutex_unlock(&g_monitor_mutex);
}

static int arc_monitor_acquire(ArcMonitorEntry* entry, int64_t self, int32_t milliseconds) {
    int64_t deadline = milliseconds < 0 ? 0 : arc_sched_now_ms() + milliseconds;
    while (entry->owner && entry->owner != self) {
        if (milliseconds < 0) {
            arc_cond_wait(&entry->cond, &g_monitor_mutex);
        } else {
            int64_t remaining = deadline - arc_sched_now_ms();
            if (remaining <= 0) return 0;
            arc_cond_timedwait(&entry->cond, &g_monitor_mutex, (int32_t)remaining);
        }
    }
    if (entry->count == INT32_MAX) {
        fprintf(stderr, "RuntimeError: monitor recursion limit exceeded\n");
        exit(70);
    }
    entry->owner = self;
    entry->count++;
    return 1;
}

int32_t arc_monitor_try_enter(void* object, int32_t milliseconds) {
    int64_t self = arc_current_thread_id();
    arc_mutex_lock(&g_monitor_mutex);
    ArcMonitorEntry* entry = arc_monitor_find(object, 1);
    int acquired = arc_monitor_acquire(entry, self, milliseconds);
    arc_mutex_unlock(&g_monitor_mutex);
    return acquired;
}

void arc_monitor_enter(void* object) {
    arc_monitor_try_enter(object, -1);
}

int32_t arc_monitor_exit(void* object) {
    int64_t self = arc_current_thread_id();
    arc_mutex_lock(&g_monitor_mutex);
    ArcMonitorEntry* entry = arc_monitor_find(object, 0);
    if (!entry || entry->owner != self || entry->count <= 0) {
        arc_mutex_unlock(&g_monitor_mutex);
        return -1;
    }
    if (--entry->count == 0) {
        entry->owner = 0;
        arc_cond_broadcast(&entry->cond);
    }
    arc_mutex_unlock(&g_monitor_mutex);
    return 0;
}

int32_t arc_monitor_wait_ms(void* object, int32_t milliseconds) {
    int64_t self = arc_current_thread_id();
    arc_mutex_lock(&g_monitor_mutex);
    ArcMonitorEntry* entry = arc_monitor_find(object, 0);
    if (!entry || entry->owner != self || entry->count != 1) {
        arc_mutex_unlock(&g_monitor_mutex);
        return -1;
    }

    ArcMonitorWaiter waiter = { 0, NULL };
    ArcMonitorWaiter** link = &entry->waiters;
    while (*link) link = &(*link)->next;
    *link = &waiter;
    entry->owner = 0;
    entry->count = 0;
    arc_cond_broadcast(&entry->cond);

    int64_t deadline = milliseconds < 0 ? 0 : arc_sched_now_ms() + milliseconds;
    while (!waiter.signalled) {
        if (milliseconds < 0) {
            arc_cond_wait(&entry->cond, &g_monitor_mutex);
        } else {
            int64_t remaining = deadline - arc_sched_now_ms();
            if (remaining <= 0) break;
            arc_cond_timedwait(&entry->cond, &g_monitor_mutex, (int32_t)remaining);
        }
    }

    link = &entry->waiters;
    while (*link != &waiter) link = &(*link)->next;
    *link = waiter.next;
    arc_monitor_acquire(entry, self, -1);
    arc_mutex_unlock(&g_monitor_mutex);
    return waiter.signalled;
}

int32_t arc_monitor_wait(void* object) {
    return arc_monitor_wait_ms(object, -1);
}

int32_t arc_monitor_pulse(void* object) {
    int64_t self = arc_current_thread_id();
    arc_mutex_lock(&g_monitor_mutex);
    ArcMonitorEntry* entry = arc_monitor_find(object, 0);
    if (!entry || entry->owner != self || entry->count <= 0) {
        arc_mutex_unlock(&g_monitor_mutex);
        return -1;
    }
    ArcMonitorWaiter* waiter = entry->waiters;
    while (waiter && waiter->signalled) waiter = waiter->next;
    if (waiter) {
        waiter->signalled = 1;
        arc_cond_broadcast(&entry->cond);
    }
    arc_mutex_unlock(&g_monitor_mutex);
    return 0;
}

int64_t arc_worker_pending_count(void) {
    int64_t count;
    arc_mutex_lock(&g_pool_mutex);
    count = g_work_pending;
    arc_mutex_unlock(&g_pool_mutex);
    return count;
}

static void arc_invoke_action(void* delegate_obj) {
    DelegateNode* node = (DelegateNode*)delegate_obj;
    while (node) {
        void (*fn)(void*) = (void (*)(void*))(uintptr_t)node->function;
        fn(node->target);
        if (arc_exception) {
            void* ex = arc_exception;
            arc_exception = 0;
            arc_release(ex);
            break;
        }
        node = node->next;
    }
}

static void arc_worker_loop(void) {
    for (;;) {
        ArcWorkItem* item;
        arc_mutex_lock(&g_pool_mutex);
        while (!g_work_head && !g_pool_shutdown) {
            arc_cond_wait(&g_pool_work_cv, &g_pool_mutex);
        }
        if (!g_work_head && g_pool_shutdown) {
            arc_mutex_unlock(&g_pool_mutex);
            break;
        }
        item = g_work_head;
        g_work_head = item->next;
        if (!g_work_head) {
            g_work_tail = 0;
        }
        arc_mutex_unlock(&g_pool_mutex);

        arc_invoke_action(item->action);
        arc_release(item->action);
        free(item);

        arc_mutex_lock(&g_pool_mutex);
        g_work_pending--;
        if (g_work_pending == 0) {
            arc_cond_broadcast(&g_pool_idle_cv);
        }
        arc_mutex_unlock(&g_pool_mutex);

        /* Wake any thread waiting in AsyncScheduler.RunUntil. */
        arc_sched_lock();
        arc_sched_notify_all();
        arc_sched_unlock();
    }
    arc_thread_cleanup();
}

#ifdef _WIN32
static DWORD WINAPI arc_worker_entry(LPVOID param) {
    (void)param;
    arc_worker_loop();
    return 0;
}
#else
static void* arc_worker_entry(void* param) {
    (void)param;
    arc_worker_loop();
    return 0;
}
#endif

static void arc_worker_ensure_started(void) {
    int i;
    if (g_pool_started) return;
    arc_publish_all_roots();
    g_pool_shutdown = 0;
    for (i = 0; i < ARC_WORKER_COUNT; i++) {
#ifdef _WIN32
        g_workers[i] = CreateThread(NULL, 0, arc_worker_entry, NULL, 0, NULL);
        if (!g_workers[i]) {
            fprintf(stderr, "RuntimeError: failed to create worker thread\n");
            exit(70);
        }
#else
        if (pthread_create(&g_workers[i], NULL, arc_worker_entry, NULL) != 0) {
            fprintf(stderr, "RuntimeError: failed to create worker thread\n");
            exit(70);
        }
#endif
    }
    g_pool_started = 1;
}

void arc_worker_enqueue(void* action) {
    ArcWorkItem* item;
    if (!action) return;
    arc_publish(action);
    arc_retain(action);
    item = (ArcWorkItem*)malloc(sizeof(ArcWorkItem));
    if (!item) {
        arc_release(action);
        fprintf(stderr, "OutOfMemoryException: cannot allocate worker queue item\n");
        exit(70);
    }
    item->action = action;
    item->next = 0;

    arc_mutex_lock(&g_pool_mutex);
    arc_worker_ensure_started();
    if (g_work_tail) {
        g_work_tail->next = item;
    } else {
        g_work_head = item;
    }
    g_work_tail = item;
    g_work_pending++;
    arc_cond_signal(&g_pool_work_cv);
    arc_mutex_unlock(&g_pool_mutex);
}

void arc_worker_shutdown(void) {
    int i;
    arc_mutex_lock(&g_pool_mutex);
    if (!g_pool_started) {
        arc_mutex_unlock(&g_pool_mutex);
        arc_thread_cleanup();
        return;
    }
    /* Wait until all queued and active work items have completed. */
    while (g_work_pending > 0) {
        arc_cond_wait(&g_pool_idle_cv, &g_pool_mutex);
    }
    g_pool_shutdown = 1;
    arc_cond_broadcast(&g_pool_work_cv);
    arc_mutex_unlock(&g_pool_mutex);

    for (i = 0; i < ARC_WORKER_COUNT; i++) {
#ifdef _WIN32
        WaitForSingleObject(g_workers[i], INFINITE);
        CloseHandle(g_workers[i]);
        g_workers[i] = NULL;
#else
        pthread_join(g_workers[i], NULL);
#endif
    }

    arc_mutex_lock(&g_pool_mutex);
    g_pool_started = 0;
    g_pool_shutdown = 0;
    arc_mutex_unlock(&g_pool_mutex);
    arc_thread_cleanup();
}
