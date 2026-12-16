#include <stdio.h>
#include <stdint.h>
#include "native_lib_cli.h"

int main(void)
{
    int32_t sum = -1;
    int64_t mixed;
    double fma;
    int32_t acc;
    if (add_i32(19, 23, &sum) != ARCSHARP_INVALID_STATE || sum != -1 ||
        arc_library_shutdown() != ARCSHARP_INVALID_STATE ||
        arc_library_init() != ARCSHARP_OK ||
        arc_library_init() != ARCSHARP_INVALID_STATE ||
        add_i32(19, 23, NULL) != ARCSHARP_INVALID_ARGUMENT ||
        divide_i32(0, &sum) != ARCSHARP_EXCEPTION || sum != -1 ||
        divide_i32(2, &sum) != ARCSHARP_OK || sum != 21 ||
        add_i32(19, 23, &sum) != ARCSHARP_OK ||
        mix_widths(-10, 20, -300, 400, 5000u, 60000ull, &mixed) != ARCSHARP_OK ||
        fma_f64(2.5f, 4.0, 1.5, &fma) != ARCSHARP_OK ||
        add_accum(7) != ARCSHARP_OK || add_accum(5) != ARCSHARP_OK ||
        get_accum(&acc) != ARCSHARP_OK ||
        arc_library_shutdown() != ARCSHARP_OK ||
        arc_library_shutdown() != ARCSHARP_INVALID_STATE ||
        arc_library_init() != ARCSHARP_INVALID_STATE ||
        add_i32(1, 2, &sum) != ARCSHARP_INVALID_STATE) {
        return 1;
    }
    printf("sum=%d mixed=%lld fma=%.1f acc=%d\n", sum, (long long)mixed, fma, acc);
    return (sum == 42 && mixed == 65110 && fma == 11.5 && acc == 12) ? 0 : 1;
}
