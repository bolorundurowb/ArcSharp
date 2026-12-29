#ifdef _WIN32
#include <io.h>
#include <fcntl.h>
#include <sys/stat.h>
#include <errno.h>
#include <windows.h>
#else
#include <unistd.h>
#include <fcntl.h>
#include <sys/stat.h>
#include <dirent.h>
#include <errno.h>
#endif

static _Thread_local int32_t arc_io_last_error_code = 0;

int32_t arc_io_last_error(void) {
    return arc_io_last_error_code;
}

int32_t arc_io_path_sep(void) {
#ifdef _WIN32
    return '\\';
#else
    return '/';
#endif
}

static int32_t arc_io_map_errno(int err) {
    if (err == ENOENT) return 1;
    if (err == ENOTDIR) return 2;
    if (err == EACCES || err == EPERM) return 3;
    return 4;
}

#ifdef _WIN32
static int32_t arc_io_map_win32(DWORD err) {
    if (err == ERROR_FILE_NOT_FOUND) return 1;
    if (err == ERROR_PATH_NOT_FOUND) return 2;
    if (err == ERROR_ACCESS_DENIED) return 3;
    return 4;
}

static wchar_t* arc_io_to_wide(void* s) {
    if (!s) return NULL;
    intptr_t len = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    /* A managed string can contain NUL; native path APIs cannot. */
    for (intptr_t i = 0; i < len; i++) {
        if (data[i] == 0) return NULL;
    }
    wchar_t* out = (wchar_t*)malloc(((size_t)len + 1) * sizeof(wchar_t));
    if (!out) return NULL;
    for (intptr_t i = 0; i < len; i++) out[i] = (wchar_t)data[i];
    out[len] = 0;
    return out;
}

static void* arc_io_from_wide(const wchar_t* w) {
    size_t len = wcslen(w);
    void* s = arc_str_alloc((intptr_t)len, "<io>");
    uint16_t* dst = (uint16_t*)arc_str_data(s);
    for (size_t i = 0; i < len; i++) dst[i] = (uint16_t)w[i];
    return s;
}
#else
static char* arc_io_to_utf8(void* s) {
    if (!s) return NULL;
    intptr_t len = arc_str_length(s);
    const uint16_t* data = arc_str_data(s);
    for (intptr_t i = 0; i < len; i++) {
        if (data[i] == 0) return NULL;
    }
    size_t cap = (size_t)len * 4 + 1;
    char* out = (char*)malloc(cap);
    if (!out) return NULL;
    size_t pos = 0;
    for (intptr_t i = 0; i < len; i++) {
        unsigned int scalar = arc_utf16_scalar(data, len, &i);
        unsigned char bytes[4];
        int count = arc_utf8_unit(scalar, bytes);
        for (int k = 0; k < count; k++) out[pos++] = (char)bytes[k];
    }
    out[pos] = 0;
    return out;
}
#endif

int64_t arc_io_open(void* path_str, int32_t mode, int32_t access) {
    arc_io_last_error_code = 0;
    int flags = 0;
#ifdef _WIN32
    flags |= _O_BINARY;
#endif
    if (access == 1) flags |= O_RDONLY;
    else if (access == 2) flags |= O_WRONLY;
    else flags |= O_RDWR;

    /* FileMode: 1=CreateNew, 2=Create, 3=Open, 4=OpenOrCreate, 5=Truncate, 6=Append */
    if (mode == 1) flags |= O_CREAT | O_EXCL;
    else if (mode == 2) flags |= O_CREAT | O_TRUNC;
    else if (mode == 4) flags |= O_CREAT;
    else if (mode == 5) flags |= O_TRUNC;
    else if (mode == 6) flags |= O_CREAT | O_APPEND;

#ifdef _WIN32
    wchar_t* wpath = arc_io_to_wide(path_str);
    if (!wpath) { arc_io_last_error_code = 4; return -1; }
    int fd = _wopen(wpath, flags, _S_IREAD | _S_IWRITE);
    int saved = errno;
    free(wpath);
    if (fd < 0) {
        arc_io_last_error_code = arc_io_map_errno(saved);
        return -1;
    }
    return (int64_t)fd;
#else
    char* upath = arc_io_to_utf8(path_str);
    if (!upath) { arc_io_last_error_code = 4; return -1; }
    int fd = open(upath, flags, 0666);
    int saved = errno;
    free(upath);
    if (fd < 0) {
        arc_io_last_error_code = arc_io_map_errno(saved);
        return -1;
    }
    return (int64_t)fd;
#endif
}

int32_t arc_io_close(int64_t handle) {
    if (handle < 0) return 0;
#ifdef _WIN32
    return _close((int)handle);
#else
    return close((int)handle);
#endif
}

/* Validate again at the native boundary before copying or passing a size
   to an OS API, even when the managed caller has checked its arguments. */
static int arc_byte_range_valid(void* array, int32_t offset, int32_t count) {
    return array && offset >= 0 && count >= 0
        && offset <= arc_array_length(array) && count <= arc_array_length(array) - offset;
}

int32_t arc_io_read(int64_t handle, void* buffer_arr, int32_t offset, int32_t count) {
    arc_io_last_error_code = 0;
    if (!arc_byte_range_valid(buffer_arr, offset, count)) {
        arc_io_last_error_code = 4;
        return -1;
    }
    if (count == 0) return 0;
    unsigned char local[4096];
    unsigned char* tmp = count <= 4096 ? local : (unsigned char*)malloc((size_t)count);
    if (!tmp) { arc_io_last_error_code = 4; return -1; }
#ifdef _WIN32
    int n = _read((int)handle, tmp, (unsigned int)count);
#else
    ssize_t n = read((int)handle, tmp, (size_t)count);
#endif
    if (n < 0) {
        arc_io_last_error_code = arc_io_map_errno(errno);
        if (tmp != local) free(tmp);
        return -1;
    }
    uint64_t* slots = (uint64_t*)((char*)buffer_arr + ARC_ARRAY_ELEMENTS_OFFSET);
    for (int32_t i = 0; i < (int32_t)n; i++) {
        slots[offset + i] = (uint64_t)tmp[i];
    }
    if (tmp != local) free(tmp);
    return (int32_t)n;
}

int32_t arc_io_write(int64_t handle, void* buffer_arr, int32_t offset, int32_t count) {
    arc_io_last_error_code = 0;
    if (!arc_byte_range_valid(buffer_arr, offset, count)) {
        arc_io_last_error_code = 4;
        return -1;
    }
    if (count == 0) return 0;
    unsigned char local[4096];
    unsigned char* tmp = count <= 4096 ? local : (unsigned char*)malloc((size_t)count);
    if (!tmp) { arc_io_last_error_code = 4; return -1; }
    const uint64_t* slots = (const uint64_t*)((char*)buffer_arr + ARC_ARRAY_ELEMENTS_OFFSET);
    for (int32_t i = 0; i < count; i++) {
        tmp[i] = (unsigned char)(slots[offset + i] & 0xFF);
    }
    const unsigned char* src = tmp;
    int32_t remaining = count;
    while (remaining > 0) {
#ifdef _WIN32
        int n = _write((int)handle, src, (unsigned int)remaining);
#else
        ssize_t n = write((int)handle, src, (size_t)remaining);
#endif
        if (n <= 0) {
            arc_io_last_error_code = n < 0 ? arc_io_map_errno(errno) : 4;
            if (tmp != local) free(tmp);
            return -1;
        }
        src += n;
        remaining -= (int32_t)n;
    }
    if (tmp != local) free(tmp);
    return 0;
}

int64_t arc_io_seek(int64_t handle, int64_t offset, int32_t origin) {
    arc_io_last_error_code = 0;
    int whence = origin == 0 ? SEEK_SET : (origin == 1 ? SEEK_CUR : SEEK_END);
#ifdef _WIN32
    __int64 pos = _lseeki64((int)handle, offset, whence);
#else
    off_t pos = lseek((int)handle, (off_t)offset, whence);
#endif
    if (pos < 0) {
        arc_io_last_error_code = arc_io_map_errno(errno);
        return -1;
    }
    return (int64_t)pos;
}

int64_t arc_io_length(int64_t handle) {
    arc_io_last_error_code = 0;
#ifdef _WIN32
    struct __stat64 st;
    if (_fstat64((int)handle, &st) != 0) {
        arc_io_last_error_code = arc_io_map_errno(errno);
        return -1;
    }
    return (int64_t)st.st_size;
#else
    struct stat st;
    if (fstat((int)handle, &st) != 0) {
        arc_io_last_error_code = arc_io_map_errno(errno);
        return -1;
    }
    return (int64_t)st.st_size;
#endif
}

int32_t arc_io_same_file(int64_t first, int64_t second) {
#ifdef _WIN32
    BY_HANDLE_FILE_INFORMATION a, b;
    if (!GetFileInformationByHandle((HANDLE)_get_osfhandle((int)first), &a) ||
        !GetFileInformationByHandle((HANDLE)_get_osfhandle((int)second), &b)) {
        return -1;
    }
    return a.dwVolumeSerialNumber == b.dwVolumeSerialNumber &&
        a.nFileIndexHigh == b.nFileIndexHigh && a.nFileIndexLow == b.nFileIndexLow;
#else
    struct stat a, b;
    if (fstat((int)first, &a) != 0 || fstat((int)second, &b) != 0) {
        return -1;
    }
    return a.st_dev == b.st_dev && a.st_ino == b.st_ino;
#endif
}

int32_t arc_io_file_exists(void* path_str) {
    if (!path_str) return 0;
#ifdef _WIN32
    wchar_t* wpath = arc_io_to_wide(path_str);
    if (!wpath) return 0;
    DWORD attr = GetFileAttributesW(wpath);
    free(wpath);
    return (attr != INVALID_FILE_ATTRIBUTES && !(attr & FILE_ATTRIBUTE_DIRECTORY)) ? 1 : 0;
#else
    char* upath = arc_io_to_utf8(path_str);
    if (!upath) return 0;
    struct stat st;
    int ok = (stat(upath, &st) == 0 && S_ISREG(st.st_mode)) ? 1 : 0;
    free(upath);
    return ok;
#endif
}

int32_t arc_io_dir_exists(void* path_str) {
    if (!path_str) return 0;
#ifdef _WIN32
    wchar_t* wpath = arc_io_to_wide(path_str);
    if (!wpath) return 0;
    DWORD attr = GetFileAttributesW(wpath);
    free(wpath);
    return (attr != INVALID_FILE_ATTRIBUTES && (attr & FILE_ATTRIBUTE_DIRECTORY)) ? 1 : 0;
#else
    char* upath = arc_io_to_utf8(path_str);
    if (!upath) return 0;
    struct stat st;
    int ok = (stat(upath, &st) == 0 && S_ISDIR(st.st_mode)) ? 1 : 0;
    free(upath);
    return ok;
#endif
}

int32_t arc_io_dir_create(void* path_str) {
    arc_io_last_error_code = 0;
#ifdef _WIN32
    wchar_t* wpath = arc_io_to_wide(path_str);
    if (!wpath) { arc_io_last_error_code = 4; return -1; }
    BOOL ok = CreateDirectoryW(wpath, NULL);
    DWORD err = ok ? 0 : GetLastError();
    free(wpath);
    if (!ok && err != ERROR_ALREADY_EXISTS) {
        arc_io_last_error_code = arc_io_map_win32(err);
        return -1;
    }
    return 0;
#else
    char* upath = arc_io_to_utf8(path_str);
    if (!upath) { arc_io_last_error_code = 4; return -1; }
    int rc = mkdir(upath, 0777);
    int saved = errno;
    free(upath);
    if (rc != 0 && saved != EEXIST) {
        arc_io_last_error_code = arc_io_map_errno(saved);
        return -1;
    }
    return 0;
#endif
}

int32_t arc_io_file_delete(void* path_str) {
    arc_io_last_error_code = 0;
#ifdef _WIN32
    wchar_t* wpath = arc_io_to_wide(path_str);
    if (!wpath) { arc_io_last_error_code = 4; return -1; }
    BOOL ok = DeleteFileW(wpath);
    DWORD err = ok ? 0 : GetLastError();
    free(wpath);
    if (!ok && err != ERROR_FILE_NOT_FOUND) {
        arc_io_last_error_code = arc_io_map_win32(err);
        return -1;
    }
    return 0;
#else
    char* upath = arc_io_to_utf8(path_str);
    if (!upath) { arc_io_last_error_code = 4; return -1; }
    int rc = unlink(upath);
    int saved = errno;
    free(upath);
    if (rc != 0 && saved != ENOENT) {
        arc_io_last_error_code = arc_io_map_errno(saved);
        return -1;
    }
    return 0;
#endif
}

int32_t arc_io_dir_delete(void* path_str) {
    arc_io_last_error_code = 0;
#ifdef _WIN32
    wchar_t* wpath = arc_io_to_wide(path_str);
    if (!wpath) { arc_io_last_error_code = 4; return -1; }
    BOOL ok = RemoveDirectoryW(wpath);
    DWORD err = ok ? 0 : GetLastError();
    free(wpath);
    if (!ok) {
        arc_io_last_error_code = arc_io_map_win32(err);
        return -1;
    }
    return 0;
#else
    char* upath = arc_io_to_utf8(path_str);
    if (!upath) { arc_io_last_error_code = 4; return -1; }
    int rc = rmdir(upath);
    int saved = errno;
    free(upath);
    if (rc != 0) {
        arc_io_last_error_code = arc_io_map_errno(saved);
        return -1;
    }
    return 0;
#endif
}

void* arc_io_dir_list(void* path_str, int32_t kind, const void* identity) {
    arc_io_last_error_code = 0;
    size_t cap = 16;
    size_t count = 0;
    void** items = (void**)malloc(cap * sizeof(void*));
    if (!items) { arc_io_last_error_code = 4; return NULL; }

#ifdef _WIN32
    wchar_t* wpath = arc_io_to_wide(path_str);
    if (!wpath) { free(items); arc_io_last_error_code = 4; return NULL; }
    size_t wlen = wcslen(wpath);
    wchar_t* pattern = (wchar_t*)malloc((wlen + 3) * sizeof(wchar_t));
    if (!pattern) { free(wpath); free(items); arc_io_last_error_code = 4; return NULL; }
    memcpy(pattern, wpath, wlen * sizeof(wchar_t));
    int need_sep = (wlen > 0 && wpath[wlen - 1] != L'\\' && wpath[wlen - 1] != L'/');
    size_t p = wlen;
    if (need_sep) pattern[p++] = L'\\';
    pattern[p++] = L'*';
    pattern[p] = 0;

    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(pattern, &fd);
    if (h == INVALID_HANDLE_VALUE) {
        DWORD err = GetLastError();
        free(pattern);
        free(wpath);
        free(items);
        if (err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND) {
            arc_io_last_error_code = 2;
        } else {
            arc_io_last_error_code = arc_io_map_win32(err);
        }
        return NULL;
    }

    do {
        if (wcscmp(fd.cFileName, L".") == 0 || wcscmp(fd.cFileName, L"..") == 0) continue;
        int is_dir = (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
        if (kind == 0 && is_dir) continue;
        if (kind == 1 && !is_dir) continue;
        if (count == cap) {
            cap *= 2;
            void** grown = (void**)realloc(items, cap * sizeof(void*));
            if (!grown) { FindClose(h); free(pattern); free(wpath); for (size_t i = 0; i < count; i++) arc_release(items[i]); free(items); arc_io_last_error_code = 4; return NULL; }
            items = grown;
        }
        items[count++] = arc_io_from_wide(fd.cFileName);
    } while (FindNextFileW(h, &fd));

    FindClose(h);
    free(pattern);
    free(wpath);
#else
    char* upath = arc_io_to_utf8(path_str);
    if (!upath) { free(items); arc_io_last_error_code = 4; return NULL; }
    DIR* d = opendir(upath);
    if (!d) {
        int saved = errno;
        free(upath);
        free(items);
        arc_io_last_error_code = (saved == ENOENT) ? 2 : arc_io_map_errno(saved);
        return NULL;
    }
    size_t ulen = strlen(upath);
    struct dirent* ent;
    while ((ent = readdir(d)) != NULL) {
        if (strcmp(ent->d_name, ".") == 0 || strcmp(ent->d_name, "..") == 0) continue;
        size_t nlen = strlen(ent->d_name);
        char* full = (char*)malloc(ulen + nlen + 2);
        if (!full) { closedir(d); free(upath); for (size_t i = 0; i < count; i++) arc_release(items[i]); free(items); arc_io_last_error_code = 4; return NULL; }
        memcpy(full, upath, ulen);
        size_t pos = ulen;
        if (ulen > 0 && upath[ulen - 1] != '/') full[pos++] = '/';
        memcpy(full + pos, ent->d_name, nlen + 1);
        struct stat st;
        int is_dir = (stat(full, &st) == 0 && S_ISDIR(st.st_mode)) ? 1 : 0;
        free(full);
        if (kind == 0 && is_dir) continue;
        if (kind == 1 && !is_dir) continue;
        if (count == cap) {
            cap *= 2;
            void** grown = (void**)realloc(items, cap * sizeof(void*));
            if (!grown) { closedir(d); free(upath); for (size_t i = 0; i < count; i++) arc_release(items[i]); free(items); arc_io_last_error_code = 4; return NULL; }
            items = grown;
        }
        items[count++] = arc_str_new(ent->d_name, (intptr_t)nlen, "<io>");
    }
    closedir(d);
    free(upath);
#endif

    void* arr = arc_array_new((intptr_t)count, ARC_ARRAY_REFERENCE, NULL, identity, "<io>");
    void** elements = (void**)((char*)arr + ARC_ARRAY_ELEMENTS_OFFSET);
    for (size_t i = 0; i < count; i++) elements[i] = items[i];
    free(items);
    return arr;
}

int32_t arc_io_set_length(int64_t handle, int64_t length) {
    arc_io_last_error_code = 0;
    if (length < 0) { arc_io_last_error_code = 4; return -1; }
#ifdef _WIN32
    if (_chsize_s((int)handle, length) != 0) {
        arc_io_last_error_code = arc_io_map_errno(errno);
        return -1;
    }
#else
    if (ftruncate((int)handle, (off_t)length) != 0) {
        arc_io_last_error_code = arc_io_map_errno(errno);
        return -1;
    }
#endif
    return 0;
}

int32_t arc_io_file_move(void* source_str, void* dest_str, int32_t overwrite) {
    arc_io_last_error_code = 0;
#ifdef _WIN32
    wchar_t* source = arc_io_to_wide(source_str);
    wchar_t* dest = arc_io_to_wide(dest_str);
    if (!source || !dest) { free(source); free(dest); arc_io_last_error_code = 4; return -1; }
    DWORD flags = MOVEFILE_COPY_ALLOWED | (overwrite ? MOVEFILE_REPLACE_EXISTING : 0);
    BOOL ok = MoveFileExW(source, dest, flags);
    DWORD err = ok ? 0 : GetLastError();
    free(source);
    free(dest);
    if (!ok) {
        arc_io_last_error_code = arc_io_map_win32(err);
        return -1;
    }
    return 0;
#else
    char* source = arc_io_to_utf8(source_str);
    char* dest = arc_io_to_utf8(dest_str);
    if (!source || !dest) { free(source); free(dest); arc_io_last_error_code = 4; return -1; }
    if (!overwrite && access(dest, F_OK) == 0) {
        free(source);
        free(dest);
        arc_io_last_error_code = 4;
        return -1;
    }
    if (rename(source, dest) != 0) {
        int saved = errno;
        free(source);
        free(dest);
        if (saved == EXDEV) return -2;
        arc_io_last_error_code = arc_io_map_errno(saved);
        return -1;
    }
    free(source);
    free(dest);
    return 0;
#endif
}

int32_t arc_io_dir_move(void* source_str, void* dest_str) {
    return arc_io_file_move(source_str, dest_str, 0);
}

void* arc_io_cwd_get(void) {
    arc_io_last_error_code = 0;
#ifdef _WIN32
    DWORD needed = GetCurrentDirectoryW(0, NULL);
    if (needed == 0) { arc_io_last_error_code = arc_io_map_win32(GetLastError()); return NULL; }
    wchar_t* buffer = (wchar_t*)malloc(needed * sizeof(wchar_t));
    if (!buffer) { arc_io_last_error_code = 4; return NULL; }
    DWORD written = GetCurrentDirectoryW(needed, buffer);
    if (written == 0 || written >= needed) {
        DWORD err = GetLastError();
        free(buffer);
        arc_io_last_error_code = arc_io_map_win32(err);
        return NULL;
    }
    void* result = arc_io_from_wide(buffer);
    free(buffer);
    return result;
#else
    size_t size = 256;
    while (1) {
        char* buffer = (char*)malloc(size);
        if (!buffer) { arc_io_last_error_code = 4; return NULL; }
        if (getcwd(buffer, size)) {
            void* result = arc_str_new(buffer, (intptr_t)strlen(buffer), "<io>");
            free(buffer);
            return result;
        }
        int saved = errno;
        free(buffer);
        if (saved != ERANGE) {
            arc_io_last_error_code = arc_io_map_errno(saved);
            return NULL;
        }
        size *= 2;
    }
#endif
}

int32_t arc_io_cwd_set(void* path_str) {
    arc_io_last_error_code = 0;
#ifdef _WIN32
    wchar_t* path = arc_io_to_wide(path_str);
    if (!path) { arc_io_last_error_code = 4; return -1; }
    BOOL ok = SetCurrentDirectoryW(path);
    DWORD err = ok ? 0 : GetLastError();
    free(path);
    if (!ok) {
        arc_io_last_error_code = arc_io_map_win32(err);
        return -1;
    }
    return 0;
#else
    char* path = arc_io_to_utf8(path_str);
    if (!path) { arc_io_last_error_code = 4; return -1; }
    int rc = chdir(path);
    int saved = errno;
    free(path);
    if (rc != 0) {
        arc_io_last_error_code = arc_io_map_errno(saved);
        return -1;
    }
    return 0;
#endif
}

void* arc_io_temp_path(void) {
    arc_io_last_error_code = 0;
#ifdef _WIN32
    DWORD needed = GetTempPathW(0, NULL);
    if (needed == 0) { arc_io_last_error_code = arc_io_map_win32(GetLastError()); return NULL; }
    wchar_t* buffer = (wchar_t*)malloc((needed + 1) * sizeof(wchar_t));
    if (!buffer) { arc_io_last_error_code = 4; return NULL; }
    DWORD written = GetTempPathW(needed + 1, buffer);
    if (written == 0) {
        DWORD err = GetLastError();
        free(buffer);
        arc_io_last_error_code = arc_io_map_win32(err);
        return NULL;
    }
    void* result = arc_io_from_wide(buffer);
    free(buffer);
    return result;
#else
    const char* tmp = getenv("TMPDIR");
    if (!tmp || !tmp[0]) tmp = "/tmp";
    size_t len = strlen(tmp);
    int slash = len == 0 || tmp[len - 1] != '/';
    char* buffer = (char*)malloc(len + (slash ? 2 : 1));
    if (!buffer) { arc_io_last_error_code = 4; return NULL; }
    memcpy(buffer, tmp, len);
    if (slash) buffer[len++] = '/';
    buffer[len] = 0;
    void* result = arc_str_new(buffer, (intptr_t)len, "<io>");
    free(buffer);
    return result;
#endif
}
