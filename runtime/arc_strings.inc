static void arc_str_deinit(void* p) { (void)p; }
static TypeInfo arc_str_ti = { "string", 0, arc_str_deinit, 0, 0, 0, 0 };

static uint16_t* arc_str_data(void* s) { return (uint16_t*)((char*)s + 32); }

int32_t arc_str_check_length(intptr_t len) {
    if (len > INT32_MAX) {
        fprintf(stderr, "OutOfMemoryException: string is too long\n");
        exit(70);
    }
    return (int32_t)len;
}

static void* arc_str_alloc(intptr_t len, const char* site) {
    arc_str_check_length(len);
    ObjHeader* h = (ObjHeader*)arc_zalloc(32 + (size_t)len * sizeof(uint16_t), "a string");
    h->strong = 1; h->weak = 1; h->type = &arc_str_ti;
    *(intptr_t*)((char*)h + 24) = len;
    ARC_ACCOUNT(g_alloc++);
    track(h, site);
    return h;
}

void* arc_str_literal(const uint16_t* data, intptr_t len, const char* site) {
    void* result = arc_str_alloc(len, site);
    if (len) memcpy(arc_str_data(result), data, (size_t)len * sizeof(uint16_t));
    return result;
}

/* A null output counts UTF-16 code units. Both passes use the same decoder
   so malformed input consumes the same space when measured and written. */
static intptr_t arc_utf8_decode(const unsigned char* data, intptr_t len, uint16_t* output) {
    intptr_t count = 0;
    for (intptr_t i = 0; i < len;) {
        unsigned int scalar = data[i++];
        if (scalar >= 0x80) {
            int more = scalar >= 0xF0 ? 3 : scalar >= 0xE0 ? 2 : scalar >= 0xC2 ? 1 : 0;
            unsigned int min = more == 3 ? 0x10000 : more == 2 ? 0x800 : 0x80;
            scalar = more ? scalar & (0x7F >> (more + 1)) : 0xFFFD;
            for (int j = 0; j < more; j++) {
                if (i >= len || (data[i] & 0xC0) != 0x80) {
                    scalar = 0xFFFD;
                    break;
                }
                scalar = (scalar << 6) | (data[i++] & 0x3F);
            }
            if (scalar < min || scalar > 0x10FFFF || (scalar >= 0xD800 && scalar <= 0xDFFF))
                scalar = 0xFFFD;
        }
        if (scalar > 0xFFFF) {
            scalar -= 0x10000;
            if (output) output[count] = (uint16_t)(0xD800 + (scalar >> 10));
            count++;
            scalar = 0xDC00 + (scalar & 0x3FF);
        }
        if (output) output[count] = (uint16_t)scalar;
        count++;
    }
    return count;
}

static void* arc_str_new(const char* data, intptr_t len, const char* site) {
    intptr_t count = arc_utf8_decode((const unsigned char*)data, len, NULL);
    void* result = arc_str_alloc(count, site);
    arc_utf8_decode((const unsigned char*)data, len, arc_str_data(result));
    return result;
}

void* arc_str_lit(const char* data, intptr_t len, const char* site) { return arc_str_new(data, len, site); }
intptr_t arc_str_length(void* s) { return s ? *(intptr_t*)((char*)s + 24) : 0; }

/* The managed char[] uses one eight-byte slot per UTF-16 code unit. These
   internal helpers copy values across the slot/packed-string boundary. */
void arc_str_copy_to_chars(void* value, void* buffer, int32_t offset) {
    if (!value || !buffer) {
        arc_raise(ARC_EXC_ARGUMENT_NULL, "StringBuilder buffer or value was null.");
        return;
    }
    intptr_t len = arc_str_length(value);
    intptr_t capacity = arc_array_length(buffer);
    if (offset < 0 || offset > capacity || len > capacity - offset) {
        arc_raise(ARC_EXC_ARGUMENT_OUT_OF_RANGE, "StringBuilder copy bounds were outside the buffer.");
        return;
    }
    uint64_t* slots = (uint64_t*)((char*)buffer + ARC_ARRAY_ELEMENTS_OFFSET);
    const uint16_t* source = arc_str_data(value);
    for (intptr_t i = 0; i < len; i++) slots[offset + i] = source[i];
}

void* arc_str_from_chars(void* buffer, int32_t length) {
    if (!buffer) {
        arc_raise(ARC_EXC_ARGUMENT_NULL, "StringBuilder buffer was null.");
        return NULL;
    }
    if (length < 0 || length > arc_array_length(buffer)) {
        arc_raise(ARC_EXC_ARGUMENT_OUT_OF_RANGE, "StringBuilder length was outside the buffer.");
        return NULL;
    }
    void* result = arc_str_alloc(length, "<runtime>");
    const uint64_t* slots = (const uint64_t*)((char*)buffer + ARC_ARRAY_ELEMENTS_OFFSET);
    uint16_t* target = arc_str_data(result);
    for (intptr_t i = 0; i < length; i++) target[i] = (uint16_t)slots[i];
    return result;
}

int arc_str_equal(void* a, void* b) {
    if (a == b) return 1;
    if (!a || !b) return 0;
    intptr_t len = arc_str_length(a);
    return len == arc_str_length(b) && memcmp(arc_str_data(a), arc_str_data(b), (size_t)len * sizeof(uint16_t)) == 0;
}

// Ordinal order over the UTF-16 code units, as String.CompareOrdinal does. A
// null string sorts before every other string, as LINQ ordering expects.
int arc_str_compare(void* a, void* b) {
    if (a == b) return 0;
    if (!a) return -1;
    if (!b) return 1;
    intptr_t la = arc_str_length(a), lb = arc_str_length(b);
    const uint16_t* da = arc_str_data(a);
    const uint16_t* db = arc_str_data(b);
    intptr_t shared = la < lb ? la : lb;
    for (intptr_t i = 0; i < shared; i++) {
        if (da[i] != db[i]) return da[i] < db[i] ? -1 : 1;
    }
    return la < lb ? -1 : (la > lb ? 1 : 0);
}

// FNV-1a over the code units. A null string hashes to zero, which is the hash
// the collections give a null element.
int arc_str_hash(void* s) {
    if (!s) return 0;
    intptr_t length = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    uint32_t hash = 2166136261u;
    for (intptr_t i = 0; i < length; i++) {
        hash ^= data[i];
        hash *= 16777619u;
    }
    return (int)hash;
}

void* arc_str_concat(void* a, void* b) {
    intptr_t la = arc_str_length(a), lb = arc_str_length(b);
    void* r = arc_str_alloc(la + lb, "<runtime>");
    uint16_t* buf = arc_str_data(r);
    if (la) memcpy(buf, arc_str_data(a), (size_t)la * sizeof(uint16_t));
    if (lb) memcpy(buf + la, arc_str_data(b), (size_t)lb * sizeof(uint16_t));
    return r;
}

int arc_str_index(void* s, int index) {
    if (index < 0 || index >= arc_str_length(s)) {
        arc_raise(ARC_EXC_INDEX_OUT_OF_RANGE, "Index was outside the bounds of the string.");
        return 0;
    }
    return arc_str_data(s)[index];
}

void* arc_str_substring(void* s, int start, int count, int has_count) {
    intptr_t length = arc_str_length(s);
    if (start < 0 || start > length || (has_count && (count < 0 || count > length - start))) {
        arc_raise(ARC_EXC_ARGUMENT_OUT_OF_RANGE, "Substring bounds were outside the string.");
        return NULL;
    }
    intptr_t units = has_count ? count : length - start;
    if (units == length) {
        arc_retain(s);
        return s;
    }
    return arc_str_literal(arc_str_data(s) + start, units, "<runtime>");
}

int arc_str_find(void* s, void* value, int mode) {
    if (!value) {
        arc_raise(ARC_EXC_ARGUMENT_NULL, "Value cannot be null.");
        return -1;
    }
    intptr_t count = arc_str_length(value);
    intptr_t last = arc_str_length(s) - count;
    if (last < 0) return -1;
    intptr_t first = mode == 2 ? last : 0;
    if (mode == 1) last = 0;
    for (intptr_t i = first; i <= last; i++) {
        if (!count || memcmp(arc_str_data(s) + i, arc_str_data(value), (size_t)count * sizeof(uint16_t)) == 0)
            return (int)i;
    }
    return -1;
}

int arc_str_find_char(void* s, int value) {
    intptr_t length = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    for (intptr_t i = 0; i < length; i++) {
        if (data[i] == value) return (int)i;
    }
    return -1;
}

static int arc_str_is_space(uint16_t unit) {
    return (unit >= 0x9 && unit <= 0xD) || unit == 0x20 || unit == 0x85 || unit == 0xA0
        || unit == 0x1680 || (unit >= 0x2000 && unit <= 0x200A) || unit == 0x2028
        || unit == 0x2029 || unit == 0x202F || unit == 0x205F || unit == 0x3000;
}

int arc_str_is_blank(void* s) {
    intptr_t length = arc_str_length(s);
    for (intptr_t i = 0; i < length; i++) {
        if (!arc_str_is_space(arc_str_data(s)[i])) return 0;
    }
    return 1;
}

void* arc_str_trim(void* s) {
    const uint16_t* data = arc_str_data(s);
    intptr_t start = 0, end = arc_str_length(s);
    while (start < end && arc_str_is_space(data[start])) start++;
    while (end > start && arc_str_is_space(data[end - 1])) end--;
    return arc_str_substring(s, (int)start, (int)(end - start), 1);
}

void* arc_str_replace_char(void* s, int before, int after) {
    int first = before == after ? -1 : arc_str_find_char(s, before);
    if (first < 0) {
        arc_retain(s);
        return s;
    }
    intptr_t length = arc_str_length(s);
    void* result = arc_str_literal(arc_str_data(s), length, "<runtime>");
    uint16_t* data = arc_str_data(result);
    for (intptr_t i = first; i < length; i++) {
        if (data[i] == before) data[i] = (uint16_t)after;
    }
    return result;
}

void* arc_str_replace(void* s, void* before, void* after) {
    if (!before) {
        arc_raise(ARC_EXC_ARGUMENT_NULL, "Value cannot be null.");
        return NULL;
    }
    intptr_t from = arc_str_length(before);
    if (!from) {
        arc_raise(ARC_EXC_ARGUMENT, "The value cannot be an empty string.");
        return NULL;
    }
    intptr_t length = arc_str_length(s);
    intptr_t to = arc_str_length(after);
    const uint16_t* source = arc_str_data(s);
    const uint16_t* needle = arc_str_data(before);
    size_t match_bytes = (size_t)from * sizeof(uint16_t);
    intptr_t matches = 0;
    for (intptr_t i = 0; i <= length - from;) {
        if (memcmp(source + i, needle, match_bytes) == 0) {
            matches++;
            i += from;
        } else {
            i++;
        }
    }
    if (!matches) {
        arc_retain(s);
        return s;
    }
    void* result = arc_str_alloc(length + matches * (to - from), "<runtime>");
    uint16_t* dest = arc_str_data(result);
    for (intptr_t i = 0; i < length;) {
        if (i <= length - from && memcmp(source + i, needle, match_bytes) == 0) {
            if (to) memcpy(dest, arc_str_data(after), (size_t)to * sizeof(uint16_t));
            dest += to;
            i += from;
        } else {
            *dest++ = source[i++];
        }
    }
    return result;
}

void* arc_str_newline(void) {
#ifdef _WIN32
    return arc_str_new("\r\n", 2, "<runtime>");
#else
    return arc_str_new("\n", 1, "<runtime>");
#endif
}

static void* arc_str_from_ascii(const char* data, intptr_t len, const char* site) {
    void* result = arc_str_alloc(len, site);
    uint16_t* out = arc_str_data(result);
    for (intptr_t i = 0; i < len; i++) out[i] = (uint16_t)(unsigned char)data[i];
    return result;
}

void* arc_str_from_int(intptr_t v) {
    uint16_t buf[32];
    int pos = 32;
    int negative = v < 0;
    uint64_t mag = negative ? (uint64_t)(-(v + 1)) + 1u : (uint64_t)v;
    do {
        buf[--pos] = (uint16_t)('0' + (mag % 10u));
        mag /= 10u;
    } while (mag != 0);
    if (negative) buf[--pos] = (uint16_t)'-';
    return arc_str_literal(buf + pos, 32 - pos, "<runtime>");
}
void* arc_str_from_uint(uint64_t v) {
    uint16_t buf[32];
    int pos = 32;
    do {
        buf[--pos] = (uint16_t)('0' + (v % 10u));
        v /= 10u;
    } while (v != 0);
    return arc_str_literal(buf + pos, 32 - pos, "<runtime>");
}
/* Encode a Unicode scalar for console output. */
static int arc_utf8_unit(unsigned int u, unsigned char* out) {
    if (u <= 0x7F) {
        out[0] = (unsigned char)u;
        return 1;
    }
    if (u <= 0x7FF) {
        out[0] = (unsigned char)(0xC0 | (u >> 6));
        out[1] = (unsigned char)(0x80 | (u & 0x3F));
        return 2;
    }
    if (u <= 0xFFFF && (u < 0xD800 || u > 0xDFFF)) {
        out[0] = (unsigned char)(0xE0 | (u >> 12));
        out[1] = (unsigned char)(0x80 | ((u >> 6) & 0x3F));
        out[2] = (unsigned char)(0x80 | (u & 0x3F));
        return 3;
    }
    if (u >= 0x10000 && u <= 0x10FFFF) {
        out[0] = (unsigned char)(0xF0 | (u >> 18));
        out[1] = (unsigned char)(0x80 | ((u >> 12) & 0x3F));
        out[2] = (unsigned char)(0x80 | ((u >> 6) & 0x3F));
        out[3] = (unsigned char)(0x80 | (u & 0x3F));
        return 4;
    }
    out[0] = '?';
    return 1;
}
void* arc_str_from_char(int c) {
    uint16_t unit = (uint16_t)c;
    return arc_str_literal(&unit, 1, "<runtime>");
}
void* arc_str_from_bool(int v) {
    return v ? arc_str_from_ascii("True", 4, "<runtime>") : arc_str_from_ascii("False", 5, "<runtime>");
}
void* arc_str_from_float(float v) {
    char tmp[64];
    int n = snprintf(tmp, sizeof tmp, "%g", (double)v);
    return arc_str_from_ascii(tmp, n, "<runtime>");
}
void* arc_str_from_double(double v) {
    char tmp[64];
    int n = snprintf(tmp, sizeof tmp, "%g", v);
    return arc_str_from_ascii(tmp, n, "<runtime>");
}

void* arc_str_align(void* s, int width) {
    intptr_t wanted = width < 0 ? -(intptr_t)width : width;
    intptr_t length = arc_str_length(s);
    if (length >= wanted) {
        arc_retain(s);
        return s;
    }
    void* result = arc_str_alloc(wanted, "<runtime>");
    uint16_t* data = arc_str_data(result);
    for (intptr_t i = 0; i < wanted; i++) data[i] = ' ';
    if (length)
        memcpy(data + (width < 0 ? 0 : wanted - length), arc_str_data(s), (size_t)length * sizeof(uint16_t));
    return result;
}

static int arc_str_format_spec(void* format, const char* supported, int* precision) {
    *precision = -1;
    intptr_t length = arc_str_length(format);
    if (!length) return 'G';
    const uint16_t* data = arc_str_data(format);
    int kind = data[0];
    if (!kind || kind > 127 || !strchr(supported, kind)) return 0;
    if (length > 1) {
        *precision = 0;
        for (intptr_t i = 1; i < length; i++) {
            if (data[i] < '0' || data[i] > '9' || *precision > 9) return 0;
            *precision = *precision * 10 + data[i] - '0';
        }
    }
    return kind;
}

static void* arc_str_bad_format(void) {
    arc_raise(ARC_EXC_FORMAT, "The numeric format specifier is not supported.");
    return NULL;
}

static void* arc_str_format_int(uint64_t value, int width, void* format) {
    int precision;
    int kind = arc_str_format_spec(format, "DdGgXx", &precision);
    if (!kind || ((kind == 'g' || kind == 'G') && precision > 0)) return arc_str_bad_format();
    char text[104];
    int count;
    if (kind == 'x' || kind == 'X') {
        int bits = width < 0 ? -width : width;
        if (bits != 64) value &= (UINT64_C(1) << bits) - 1;
        count = snprintf(text, sizeof text, kind == 'x' ? "%.*llx" : "%.*llX",
            precision > 0 ? precision : 1, (unsigned long long)value);
    } else {
        int negative = width < 0 && (value >> 63);
        uint64_t magnitude = negative ? UINT64_C(0) - value : value;
        int digits = (kind == 'd' || kind == 'D') && precision > 0 ? precision : 1;
        count = snprintf(text, sizeof text, "%s%.*llu", negative ? "-" : "", digits, (unsigned long long)magnitude);
    }
    return arc_str_new(text, count, "<runtime>");
}

static void* arc_str_format_real(double value, int single, void* format) {
    int precision;
    int kind = arc_str_format_spec(format, "FfEeGg", &precision);
    if (!kind) return arc_str_bad_format();
    if (isnan(value)) return arc_str_new("NaN", 3, "<runtime>");
    if (isinf(value)) return value < 0 ? arc_str_new("-Infinity", 9, "<runtime>") : arc_str_new("Infinity", 8, "<runtime>");
    char text[512];
    int count;
    if (kind == 'F' || kind == 'f') {
        count = snprintf(text, sizeof text, "%.*f", precision < 0 ? 2 : precision, value);
    } else if (kind == 'E' || kind == 'e') {
        count = snprintf(text, sizeof text, kind == 'E' ? "%.*E" : "%.*e", precision < 0 ? 6 : precision, value);
        char* exponent = strchr(text, kind);
        if (exponent && strlen(exponent) == 4) {
            memmove(exponent + 3, exponent + 2, 3);
            exponent[2] = '0';
            count++;
        }
    } else if (precision > 0) {
        count = snprintf(text, sizeof text, kind == 'G' ? "%.*G" : "%.*g", precision, value);
    } else {
        int limit = single ? 9 : 17;
        for (int digits = 1;; digits++) {
            count = snprintf(text, sizeof text, kind == 'G' ? "%.*G" : "%.*g", digits, value);
            double parsed = strtod(text, NULL);
            if ((single ? (float)parsed == (float)value : parsed == value) || digits == limit) break;
        }
    }
    return arc_str_new(text, count, "<runtime>");
}

/* Each format argument is a payload followed by its representation tag.
   Tags +/-8 through +/-64 encode signedness and integer width. */
void* arc_str_format_value(uint64_t value, int kind, void* format) {
    if (kind == 0) {
        void* text = (void*)(uintptr_t)value;
        arc_retain(text);
        return text;
    }
    if (kind == 1 || kind == 2) {
        double real;
        memcpy(&real, &value, sizeof real);
        return arc_str_format_real(real, kind == 1, format);
    }
    return arc_str_format_int(value, kind, format);
}

typedef struct ArcTextBuffer {
    uint16_t* data;
    intptr_t length;
    intptr_t capacity;
} ArcTextBuffer;

static void arc_str_buffer_add(ArcTextBuffer* buffer, const uint16_t* data, intptr_t count) {
    if (!count) return;
    intptr_t total = buffer->length + count;
    if (total > buffer->capacity) {
        intptr_t capacity = buffer->capacity + buffer->capacity / 2 + 16;
        if (capacity < total) capacity = total;
        uint16_t* grown = (uint16_t*)realloc(buffer->data, (size_t)capacity * sizeof(uint16_t));
        if (!grown) {
            fprintf(stderr, "OutOfMemoryException: cannot grow a formatting buffer\n");
            exit(70);
        }
        buffer->data = grown;
        buffer->capacity = capacity;
    }
    memcpy(buffer->data + buffer->length, data, (size_t)count * sizeof(uint16_t));
    buffer->length = total;
}

static int arc_str_read_number(const uint16_t** cursor, const uint16_t* end, int* number) {
    const uint16_t* p = *cursor;
    if (p == end || *p < '0' || *p > '9') return 0;
    int value = 0;
    do {
        int digit = *p++ - '0';
        if (value > (INT32_MAX - digit) / 10) return 0;
        value = value * 10 + digit;
    } while (p < end && *p >= '0' && *p <= '9');
    *cursor = p;
    *number = value;
    return 1;
}

void* arc_str_composite(void* format, const int64_t* arguments, intptr_t count) {
    if (!format) {
        arc_raise(ARC_EXC_ARGUMENT_NULL, "Value cannot be null.");
        return NULL;
    }
    const uint16_t* p = arc_str_data(format);
    const uint16_t* end = p + arc_str_length(format);
    ArcTextBuffer buffer = { 0 };
    while (p < end) {
        uint16_t unit = *p++;
        if (unit != '{' && unit != '}') {
            arc_str_buffer_add(&buffer, &unit, 1);
            continue;
        }
        if (p < end && *p == unit) {
            p++;
            arc_str_buffer_add(&buffer, &unit, 1);
            continue;
        }

        int index, width = 0;
        if (unit != '{' || !arc_str_read_number(&p, end, &index) || index >= count) goto invalid;
        while (p < end && *p == ' ') p++;
        if (p < end && *p == ',') {
            p++;
            while (p < end && *p == ' ') p++;
            int left = p < end && *p == '-';
            if (left) p++;
            if (!arc_str_read_number(&p, end, &width)) goto invalid;
            if (left) width = -width;
            while (p < end && *p == ' ') p++;
        }

        const uint16_t* spec = p;
        if (p < end && *p == ':') {
            spec = ++p;
            while (p < end && *p != '}' && *p != '{') p++;
        }
        if (p == end || *p != '}') goto invalid;
        int kind = (int)arguments[2 * (intptr_t)index + 1];
        void* pattern = kind && p != spec ? arc_str_literal(spec, p - spec, "<runtime>") : NULL;
        void* value = arc_str_format_value((uint64_t)arguments[2 * (intptr_t)index], kind, pattern);
        arc_release(pattern);
        if (arc_exception) {
            free(buffer.data);
            return NULL;
        }
        void* field = arc_str_align(value, width);
        arc_release(value);
        if (field) arc_str_buffer_add(&buffer, arc_str_data(field), arc_str_length(field));
        arc_release(field);
        p++;
    }
    void* result = arc_str_literal(buffer.data, buffer.length, "<runtime>");
    free(buffer.data);
    return result;

invalid:
    free(buffer.data);
    arc_raise(ARC_EXC_FORMAT, "Input string was not in a correct format.");
    return NULL;
}

/* ---- process and console -------------------------------------------- */
#ifdef _WIN32
typedef wchar_t ArcProcessChar;

static void* arc_process_string(const ArcProcessChar* text) {
    return arc_str_literal((const uint16_t*)text, (intptr_t)wcslen(text), "<process>");
}
#else
typedef char ArcProcessChar;

static void* arc_process_string(const ArcProcessChar* text) {
    return arc_str_new(text, (intptr_t)strlen(text), "<process>");
}
#endif

void* arc_process_args(int argc, const ArcProcessChar* const* argv, const void* identity) {
    int count = argc > 0 ? argc - 1 : 0;
    void* args = arc_array_new(count, ARC_ARRAY_REFERENCE, NULL, identity, "<process>");
    void** elements = (void**)((char*)args + ARC_ARRAY_ELEMENTS_OFFSET);
    for (int i = 0; i < count; i++) elements[i] = arc_process_string(argv[i + 1]);
    return args;
}

static unsigned int arc_utf16_scalar(const uint16_t* data, intptr_t length, intptr_t* index) {
    unsigned int scalar = data[*index];
    if (scalar >= 0xD800 && scalar <= 0xDBFF && *index + 1 < length
        && data[*index + 1] >= 0xDC00 && data[*index + 1] <= 0xDFFF) {
        ++(*index);
        scalar = 0x10000 + ((scalar - 0xD800) << 10) + (data[*index] - 0xDC00);
    }
    return scalar;
}

void* arc_get_environment_variable(void* name) {
    if (!name) {
        arc_raise(ARC_EXC_ARGUMENT_NULL, "Value cannot be null.");
        return NULL;
    }
    intptr_t length = arc_str_length(name);
    const uint16_t* data = arc_str_data(name);
    if (length == 0) return NULL;
    for (intptr_t i = 0; i < length; i++) {
        if (data[i] == 0 || data[i] == '=') return NULL;
    }
#ifdef _WIN32
    wchar_t* query = (wchar_t*)arc_zalloc(((size_t)length + 1) * sizeof(wchar_t), "an environment variable name");
    for (intptr_t i = 0; i < length; i++) query[i] = (wchar_t)data[i];
    const wchar_t* value = _wgetenv(query);
#else
    unsigned char* query = (unsigned char*)arc_zalloc((size_t)length * 3 + 1, "an environment variable name");
    size_t written = 0;
    for (intptr_t i = 0; i < length; i++) {
        written += (size_t)arc_utf8_unit(arc_utf16_scalar(data, length, &i), query + written);
    }
    const char* value = getenv((const char*)query);
#endif
    free(query);
    return value ? arc_process_string(value) : NULL;
}

void* arc_console_read_line(void) {
    fflush(stdout);
    int byte = fgetc(stdin);
    if (byte == EOF) return NULL;

    char local[256];
    char* data = local;
    size_t length = 0;
    size_t capacity = sizeof(local);
    while (byte != EOF && byte != '\r' && byte != '\n') {
        if (length == capacity) {
            capacity *= 2;
            char* expanded = (char*)arc_zalloc(capacity, "a console input line");
            memcpy(expanded, data, length);
            if (data != local) free(data);
            data = expanded;
        }
        data[length++] = (char)byte;
        byte = fgetc(stdin);
    }
    if (byte == '\r') {
        int next = fgetc(stdin);
        if (next != EOF && next != '\n') ungetc(next, stdin);
    }
    void* line = arc_str_new(data, (intptr_t)length, "<console>");
    if (data != local) free(data);
    return line;
}

static void arc_str_write_ex(FILE* stream, void* s, int nl) {
    unsigned char buf[1024];
    size_t used = 0;
    intptr_t length = arc_str_length(s);
    const uint16_t* data = length ? arc_str_data(s) : NULL;
    for (intptr_t i = 0; i < length; i++) {
        if (used + 4 > sizeof(buf)) {
            fwrite(buf, 1, used, stream);
            used = 0;
        }
        uint16_t unit = data[i];
        if (unit <= 0x7F) {
            buf[used++] = (unsigned char)unit;
        } else {
            unsigned int scalar = arc_utf16_scalar(data, length, &i);
            used += (size_t)arc_utf8_unit(scalar, buf + used);
        }
    }
    if (nl) {
        if (used == sizeof(buf)) {
            fwrite(buf, 1, used, stream);
            used = 0;
        }
        buf[used++] = '\n';
    }
    if (used) fwrite(buf, 1, used, stream);
}

static void arc_str_write(FILE* stream, void* s) {
    arc_str_write_ex(stream, s, 0);
}

void arc_console_write(void* s, int nl) {
    arc_str_write_ex(stdout, s, nl);
}
void arc_console_error_write(void* s, int nl) {
    arc_str_write_ex(stderr, s, nl);
}
void arc_console_write_int(long long v, int nl) {
    printf("%lld", v);
    if (nl) putchar('\n');
}
void arc_console_write_uint(uint64_t v, int nl) {
    printf("%llu", (unsigned long long)v);
    if (nl) putchar('\n');
}
void arc_console_write_char(int c, int nl) {
    unsigned char tmp[4];
    int n = arc_utf8_unit((unsigned int)c, tmp);
    fwrite(tmp, 1, (size_t)n, stdout);
    if (nl) putchar('\n');
}
void arc_console_write_bool(int v, int nl) {
    fputs(v ? "True" : "False", stdout);
    if (nl) putchar('\n');
}
void arc_console_write_float(float v, int nl) {
    printf("%g", (double)v);
    if (nl) putchar('\n');
}
void arc_console_write_double(double v, int nl) {
    printf("%g", v);
    if (nl) putchar('\n');
}
void arc_console_newline(void) { putchar('\n'); }

static uint16_t arc_ascii_upper(uint16_t c) {
    return (c >= 'a' && c <= 'z') ? (uint16_t)(c - 'a' + 'A') : c;
}

int32_t arc_str_compare_ex(void* a, void* b, int32_t comparison) {
    if (comparison != 4 && comparison != 5) {
        arc_raise(ARC_EXC_ARGUMENT, "Unsupported StringComparison value.");
        return 0;
    }
    if (a == b) return 0;
    if (!a) return -1;
    if (!b) return 1;
    intptr_t la = arc_str_length(a);
    intptr_t lb = arc_str_length(b);
    const uint16_t* da = arc_str_data(a);
    const uint16_t* db = arc_str_data(b);
    intptr_t n = la < lb ? la : lb;
    int ignore_case = (comparison == 5);
    for (intptr_t i = 0; i < n; i++) {
        uint16_t ca = ignore_case ? arc_ascii_upper(da[i]) : da[i];
        uint16_t cb = ignore_case ? arc_ascii_upper(db[i]) : db[i];
        if (ca != cb) return ca < cb ? -1 : 1;
    }
    return la < lb ? -1 : (la > lb ? 1 : 0);
}

int32_t arc_str_find_ex(void* s, void* value, int32_t start, int32_t mode, int32_t comparison) {
    if (comparison != 4 && comparison != 5) {
        arc_raise(ARC_EXC_ARGUMENT, "Unsupported StringComparison value.");
        return -1;
    }
    if (!s) {
        arc_raise(ARC_EXC_NULL_REFERENCE, "Object reference not set to an instance of an object.");
        return -1;
    }
    if (!value) {
        arc_raise(ARC_EXC_ARGUMENT_NULL, "Value cannot be null.");
        return -1;
    }
    intptr_t ls = arc_str_length(s);
    intptr_t lv = arc_str_length(value);
    if (start < 0 || start > ls) {
        arc_raise(ARC_EXC_ARGUMENT_OUT_OF_RANGE, "Specified argument was out of the range of valid values.");
        return -1;
    }
    const uint16_t* ds = arc_str_data(s);
    const uint16_t* dv = arc_str_data(value);
    int ignore_case = (comparison == 5);
    if (mode == 1) {
        if (lv > ls) return -1;
        for (intptr_t i = 0; i < lv; i++) {
            uint16_t cs = ignore_case ? arc_ascii_upper(ds[i]) : ds[i];
            uint16_t cv = ignore_case ? arc_ascii_upper(dv[i]) : dv[i];
            if (cs != cv) return -1;
        }
        return 0;
    }
    if (mode == 2) {
        if (lv > ls) return -1;
        intptr_t off = ls - lv;
        for (intptr_t i = 0; i < lv; i++) {
            uint16_t cs = ignore_case ? arc_ascii_upper(ds[off + i]) : ds[off + i];
            uint16_t cv = ignore_case ? arc_ascii_upper(dv[i]) : dv[i];
            if (cs != cv) return -1;
        }
        return (int32_t)off;
    }
    if (lv == 0) return start;
    if (lv > ls - start) return -1;
    intptr_t limit = ls - lv;
    for (intptr_t i = start; i <= limit; i++) {
        int match = 1;
        for (intptr_t j = 0; j < lv; j++) {
            uint16_t cs = ignore_case ? arc_ascii_upper(ds[i + j]) : ds[i + j];
            uint16_t cv = ignore_case ? arc_ascii_upper(dv[j]) : dv[j];
            if (cs != cv) { match = 0; break; }
        }
        if (match) return (int32_t)i;
    }
    return -1;
}

int32_t arc_int_try_parse(void* s, int32_t is_signed, int32_t bits, int64_t* out_val) {
    *out_val = 0;
    if (!s) return 0;
    intptr_t len = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    intptr_t i = 0;
    while (i < len && (data[i] == ' ' || data[i] == '\t' || data[i] == '\r' || data[i] == '\n')) i++;
    while (len > i && (data[len - 1] == ' ' || data[len - 1] == '\t' || data[len - 1] == '\r' || data[len - 1] == '\n')) len--;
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
    for (; i < len; i++) {
        uint16_t ch = data[i];
        if (ch < '0' || ch > '9') return 0;
        uint64_t digit = (uint64_t)(ch - '0');
        if (acc > (max_mag - digit) / 10) return 0;
        acc = acc * 10 + digit;
    }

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
