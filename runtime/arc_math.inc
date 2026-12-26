/* Invariant numerics helpers for Math, parsing and OS entropy. math.h is
   already included by the runtime translation unit. */

#ifndef _WIN32
#include <unistd.h>
#if defined(__APPLE__)
#include <sys/random.h>
#endif
#endif

static int arc_is_space(uint16_t ch) {
    return ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n' || ch == '\f' || ch == '\v';
}

static void arc_trim_span(const uint16_t* data, intptr_t* start, intptr_t* end) {
    while (*start < *end && arc_is_space(data[*start])) (*start)++;
    while (*end > *start && arc_is_space(data[*end - 1])) (*end)--;
}

static int arc_match_ascii(const uint16_t* data, intptr_t start, intptr_t end, const char* text) {
    intptr_t i = 0;
    while (text[i]) {
        uint16_t ch;
        char want;
        if (start + i >= end) return 0;
        ch = data[start + i];
        want = text[i];
        if (ch >= 'A' && ch <= 'Z') ch = (uint16_t)(ch - 'A' + 'a');
        if (want >= 'A' && want <= 'Z') want = (char)(want - 'A' + 'a');
        if (ch != (uint16_t)want) return 0;
        i++;
    }
    return start + i == end;
}

/* Returns 1 on success, 0 on a format error and -1 on overflow. */
int32_t arc_int_parse_status(void* s, int32_t is_signed, int32_t bits, int64_t* out_val) {
    *out_val = 0;
    if (!s) return 0;
    intptr_t len = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    intptr_t i = 0;
    while (i < len && arc_is_space(data[i])) i++;
    while (len > i && arc_is_space(data[len - 1])) len--;
    if (i >= len) return 0;

    int neg = 0;
    if (data[i] == '+') {
        i++;
    } else if (data[i] == '-') {
        if (!is_signed) return 0;
        neg = 1;
        i++;
    }
    if (i >= len) return 0;

    uint64_t max_mag;
    if (is_signed) {
        if (bits == 64) {
            max_mag = neg ? ((uint64_t)1 << 63) : (((uint64_t)1 << 63) - 1);
        } else {
            uint64_t half = (uint64_t)1 << (bits - 1);
            max_mag = neg ? half : (half - 1);
        }
    } else {
        max_mag = (bits == 64) ? UINT64_MAX : (((uint64_t)1 << bits) - 1);
    }

    uint64_t acc = 0;
    int overflow = 0;
    int digits = 0;
    for (; i < len; i++) {
        uint16_t ch = data[i];
        if (ch < '0' || ch > '9') return 0;
        digits = 1;
        uint64_t digit = (uint64_t)(ch - '0');
        if (overflow || acc > (max_mag - digit) / 10) {
            overflow = 1;
            continue;
        }
        acc = acc * 10 + digit;
    }
    if (!digits) return 0;
    if (overflow) return -1;

    if (is_signed && neg) {
        if (bits == 64 && acc == ((uint64_t)1 << 63)) {
            *out_val = INT64_MIN;
        } else {
            *out_val = -(int64_t)acc;
        }
    } else {
        *out_val = (int64_t)acc;
    }
    return 1;
}

int32_t arc_bool_try_parse(void* s, int32_t* out_val) {
    *out_val = 0;
    if (!s) return 0;
    intptr_t start = 0;
    intptr_t end = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    arc_trim_span(data, &start, &end);
    if (arc_match_ascii(data, start, end, "true")) {
        *out_val = 1;
        return 1;
    }
    if (arc_match_ascii(data, start, end, "false")) {
        *out_val = 0;
        return 1;
    }
    return 0;
}

static int arc_parse_float_text(void* s, double* out_val) {
    *out_val = 0;
    if (!s) return 0;
    intptr_t start = 0;
    intptr_t end = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    arc_trim_span(data, &start, &end);
    if (start >= end) return 0;

    int neg = 0;
    if (data[start] == '+') {
        start++;
    } else if (data[start] == '-') {
        neg = 1;
        start++;
    }
    if (start >= end) return 0;

    if (arc_match_ascii(data, start, end, "nan")) {
        *out_val = neg ? -NAN : NAN;
        return 1;
    }
    if (arc_match_ascii(data, start, end, "infinity")) {
        *out_val = neg ? -INFINITY : INFINITY;
        return 1;
    }

    double value = 0;
    int digits = 0;
    while (start < end && data[start] >= '0' && data[start] <= '9') {
        value = value * 10.0 + (double)(data[start] - '0');
        start++;
        digits = 1;
    }
    if (start < end && data[start] == '.') {
        double place = 0.1;
        start++;
        while (start < end && data[start] >= '0' && data[start] <= '9') {
            value += (double)(data[start] - '0') * place;
            place *= 0.1;
            start++;
            digits = 1;
        }
    }
    if (!digits) return 0;
    if (start < end && (data[start] == 'e' || data[start] == 'E')) {
        int exp_neg = 0;
        int exp = 0;
        int exp_digits = 0;
        start++;
        if (start < end && (data[start] == '+' || data[start] == '-')) {
            exp_neg = data[start] == '-';
            start++;
        }
        while (start < end && data[start] >= '0' && data[start] <= '9') {
            if (exp < 10000) exp = exp * 10 + (int)(data[start] - '0');
            start++;
            exp_digits = 1;
        }
        if (!exp_digits) return 0;
        value *= pow(10.0, exp_neg ? -exp : exp);
    }
    if (start != end) return 0;
    *out_val = neg ? -value : value;
    return 1;
}

int32_t arc_double_try_parse(void* s, double* out_val) {
    return arc_parse_float_text(s, out_val);
}

int32_t arc_float_try_parse(void* s, float* out_val) {
    double value;
    if (!arc_parse_float_text(s, &value)) {
        *out_val = 0;
        return 0;
    }
    *out_val = (float)value;
    return 1;
}

double arc_math_unary(int32_t op, double value) {
    switch (op) {
        case 1: return fabs(value);
        case 2: return sqrt(value);
        case 3: return cbrt(value);
        case 4: return exp(value);
        case 5: return log(value);
        case 6: return log10(value);
        case 7: return log2(value);
        case 8: return sin(value);
        case 9: return cos(value);
        case 10: return tan(value);
        case 11: return asin(value);
        case 12: return acos(value);
        case 13: return atan(value);
        case 14: return sinh(value);
        case 15: return cosh(value);
        case 16: return tanh(value);
        case 17: return floor(value);
        case 18: return ceil(value);
        case 19: return trunc(value);
        default: return value;
    }
}

double arc_math_binary(int32_t op, double left, double right) {
    switch (op) {
        case 1: return pow(left, right);
        case 2: return atan2(left, right);
        case 3: return remainder(left, right);
        case 4: return copysign(left, right);
        case 5: return fmin(left, right);
        case 6: return fmax(left, right);
        default: return left;
    }
}

/* MidpointRounding: 0 ToEven, 1 AwayFromZero, 2 ToZero, 3 ToNegativeInfinity,
   4 ToPositiveInfinity. digits is the number of fractional digits to keep. */
double arc_math_round(double value, int32_t digits, int32_t mode) {
    double scale, scaled, truncated, fraction, rounded;
    if (digits < 0) digits = 0;
    if (digits > 15) digits = 15;
    scale = pow(10.0, digits);
    scaled = value * scale;
    truncated = trunc(scaled);
    fraction = fabs(scaled - truncated);
    if (fraction > 0.5 || (fraction == 0.5 && mode == 1)
        || (fraction == 0.5 && mode == 0 && fmod(fabs(truncated), 2.0) == 1.0)
        || (fraction > 0 && mode == 3 && scaled < 0)
        || (fraction > 0 && mode == 4 && scaled > 0)) {
        rounded = truncated + (scaled < 0 ? -1.0 : 1.0);
    } else {
        rounded = truncated;
    }
    if (mode == 2) rounded = truncated;
    return rounded / scale;
}

int64_t arc_os_entropy64(void) {
    uint64_t value = 0;
#ifdef _WIN32
    unsigned int part;
    if (rand_s(&part) == 0) value = part;
    if (rand_s(&part) == 0) value |= ((uint64_t)part) << 32;
#else
    if (getentropy(&value, sizeof value) != 0) {
        value = ((uint64_t)rand() << 32) ^ (uint64_t)rand();
    }
#endif
    if (value == 0) value = 0x9E3779B97F4A7C15ULL;
    return (int64_t)value;
}

/* Returns 1 on success, 0 on a format error and -1 on overflow. */
int32_t arc_dec_parse_status(void* s, void* out) {
    DecValue zero;
    memset(&zero, 0, sizeof zero);
    if (out) dec_store(out, &zero);
    if (!s) return 0;
    intptr_t start = 0;
    intptr_t end = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    arc_trim_span(data, &start, &end);
    if (start >= end) return 0;

    int neg = 0;
    if (data[start] == '+') start++;
    else if (data[start] == '-') {
        neg = 1;
        start++;
    }
    if (start >= end) return 0;

    DecBig magnitude;
    memset(&magnitude, 0, sizeof magnitude);
    int scale = 0;
    int digits = 0;
    int seen_point = 0;
    for (; start < end; start++) {
        uint16_t ch = data[start];
        if (ch == '.' && !seen_point) {
            seen_point = 1;
            continue;
        }
        if (ch < '0' || ch > '9') return 0;
        digits = 1;
        big_mul_u32(&magnitude, 10);
        {
            DecBig add;
            big_set_u64(&add, (uint64_t)(ch - '0'));
            big_add(&magnitude, &add);
        }
        if (seen_point) {
            scale++;
            if (scale > DEC_MAX_SCALE) return -1;
        }
        if (!big_fits_96(&magnitude)) return -1;
    }
    if (!digits) return 0;
    if (dec_pack(&magnitude, scale, neg, out)) return -1;
    return 1;
}
