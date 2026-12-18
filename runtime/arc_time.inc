/* Portable monotonic stopwatch and UTC wall-clock primitives. */

#ifdef _WIN32
#include <windows.h>
#else
#include <time.h>
#endif

int64_t arc_time_stopwatch_timestamp(void)
{
#ifdef _WIN32
    LARGE_INTEGER counter;
    QueryPerformanceCounter(&counter);
    return (int64_t)counter.QuadPart;
#else
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (int64_t)ts.tv_sec * 1000000000LL + (int64_t)ts.tv_nsec;
#endif
}

int64_t arc_time_stopwatch_frequency(void)
{
#ifdef _WIN32
    LARGE_INTEGER freq;
    QueryPerformanceFrequency(&freq);
    return (int64_t)freq.QuadPart;
#else
    return 1000000000LL;
#endif
}

int64_t arc_time_utc_now_ticks(void)
{
    /* .NET ticks are 100-nanosecond intervals since 0001-01-01T00:00:00Z. */
#ifdef _WIN32
    FILETIME ft;
    GetSystemTimeAsFileTime(&ft);
    uint64_t filetime = ((uint64_t)ft.dwHighDateTime << 32) | (uint64_t)ft.dwLowDateTime;
    /* 1601-01-01T00:00:00Z is 504911232000000000 .NET ticks. */
    return (int64_t)(filetime + 504911232000000000ULL);
#else
    struct timespec ts;
    clock_gettime(CLOCK_REALTIME, &ts);
    /* 1970-01-01T00:00:00Z is 621355968000000000 .NET ticks. */
    return 621355968000000000LL + (int64_t)ts.tv_sec * 10000000LL + (int64_t)(ts.tv_nsec / 100);
#endif
}
