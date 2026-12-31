/* Isolate the runtime's slot-stripe hash and spin lock from object allocation. */
#include <stdint.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>

#ifdef _WIN32
#include <windows.h>
typedef HANDLE Thread;
#else
#include <pthread.h>
typedef pthread_t Thread;
#endif

#define STRIPES 256
#define SLOTS 8192
#define MAX_THREADS 4

#ifdef PADDED
static struct { _Alignas(64) atomic_flag flag; } locks[STRIPES];
#define FLAG(i) (&locks[i].flag)
#else
static atomic_flag locks[STRIPES];
#define FLAG(i) (&locks[i])
#endif

static uint64_t slots[SLOTS];
static atomic_int ready;
static atomic_int start;

typedef struct {
    uint64_t* slot;
    int rounds;
} Work;

static size_t stripe(const void* slot) {
    uint64_t k = (uint64_t)(uintptr_t)slot >> 3;
    k ^= k >> 17;
    return (size_t)(k & (STRIPES - 1));
}

#ifdef _WIN32
static DWORD WINAPI worker(void* arg)
#else
static void* worker(void* arg)
#endif
{
    Work* work = arg;
    atomic_flag* lock = FLAG(stripe(work->slot));
    atomic_fetch_add_explicit(&ready, 1, memory_order_release);
    while (!atomic_load_explicit(&start, memory_order_acquire)) {}
    for (int i = 0; i < work->rounds; i++) {
        while (atomic_flag_test_and_set_explicit(lock, memory_order_acquire)) {}
        (*work->slot)++;
        atomic_flag_clear_explicit(lock, memory_order_release);
    }
    return 0;
}

int main(int argc, char** argv) {
    if (argc != 4) return 1;
    int kind = atoi(argv[1]);
    int rounds = atoi(argv[2]);
    int count = atoi(argv[3]);
    if (kind < 0 || kind > 3 || rounds <= 0 || count < 1 || count > MAX_THREADS) return 1;
    Work work[MAX_THREADS];
    Thread threads[MAX_THREADS];
    for (int i = 0; i < STRIPES; i++) atomic_flag_clear(FLAG(i));

    /* Adjacent stripes (0), widely separated stripes (1), collisions (2),
       or a single shared slot (3). Select actual addresses by hash. */
    for (int i = 0; i < count; i++) {
        size_t desired = kind == 0 ? (size_t)i : kind == 1 ? (size_t)i * 64 : 0;
        uint64_t* found = NULL;
        size_t begin = kind == 3 ? 0 : (size_t)i * (SLOTS / MAX_THREADS);
        size_t end = begin + SLOTS / MAX_THREADS;
        for (size_t j = begin; j < end; j++) {
            if (stripe(&slots[j]) != desired) continue;
            int used = 0;
            for (int k = 0; k < i; k++) {
                if (work[k].slot == &slots[j]) used = 1;
            }
            if (!used || kind == 3) {
                found = &slots[j];
                break;
            }
        }
        if (!found) return 2;
        work[i].slot = found;
        work[i].rounds = rounds;
#ifdef _WIN32
        threads[i] = CreateThread(NULL, 0, worker, &work[i], 0, NULL);
        if (!threads[i]) return 2;
#else
        if (pthread_create(&threads[i], NULL, worker, &work[i]) != 0) return 2;
#endif
    }
    while (atomic_load_explicit(&ready, memory_order_acquire) != count) {}
    atomic_store_explicit(&start, 1, memory_order_release);
    for (int i = 0; i < count; i++) {
#ifdef _WIN32
        WaitForSingleObject(threads[i], INFINITE);
        CloseHandle(threads[i]);
#else
        pthread_join(threads[i], NULL);
#endif
    }
    uint64_t sum = 0;
    for (int i = 0; i < SLOTS; i++) sum += slots[i];
    printf("checksum=%llu\n", (unsigned long long)sum);
    return sum != (uint64_t)rounds * count;
}
