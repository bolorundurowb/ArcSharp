#include <stdio.h>
#include <stdint.h>
#include "native_lib_cli.h"

int main(void)
{
    int32_t sum = add_i32(19, 23);
    int64_t mixed = mix_widths(-10, 20, -300, 400, 5000u, 60000ull);
    double fma = fma_f64(2.5f, 4.0, 1.5);
    add_accum(7);
    add_accum(5);
    int32_t acc = get_accum();
    printf("sum=%d mixed=%lld fma=%.1f acc=%d\n", sum, (long long)mixed, fma, acc);
    return (sum == 42 && mixed == 65110 && fma == 11.5 && acc == 12) ? 0 : 1;
}
