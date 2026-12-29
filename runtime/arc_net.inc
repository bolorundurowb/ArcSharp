/* M20 networking: Winsock and POSIX sockets, DNS, and a readiness poller.
 * Managed objects stay on the scheduler thread. Native request records hold
 * staging bytes, addresses and DNS text until the scheduler consumes them. */

#ifndef _WIN32
#include <sys/types.h>
#include <sys/socket.h>
#include <netinet/in.h>
#include <netdb.h>
#include <arpa/inet.h>
#include <poll.h>
#include <fcntl.h>
#include <unistd.h>
#include <errno.h>
typedef int arc_socket_t;
#define ARC_INVALID_SOCKET (-1)
#else
typedef SOCKET arc_socket_t;
#define ARC_INVALID_SOCKET INVALID_SOCKET
#endif

#ifdef MSG_NOSIGNAL
#define ARC_NET_SEND_FLAGS MSG_NOSIGNAL
#else
#define ARC_NET_SEND_FLAGS 0
#endif

enum {
    ARC_NET_CONNECT = 0,
    ARC_NET_ACCEPT = 1,
    ARC_NET_SEND = 2,
    ARC_NET_RECV = 3,
    ARC_NET_SENDTO = 4,
    ARC_NET_RECVFROM = 5,
    ARC_NET_DNS = 6,
    ARC_NET_TLS_HANDSHAKE = 7,
    ARC_NET_TLS_SEND = 8,
    ARC_NET_TLS_RECV = 9
};

typedef struct ArcNetRequest {
    struct ArcNetRequest* next;
    int64_t handle;
    int32_t kind, count, offset, state, result, error;
    int32_t family, port, scope, addr_len, started;
    unsigned char addr[16];
    char* text;
    unsigned char bytes[];
} ArcNetRequest;

/* A running DNS request belongs to the resolver until getaddrinfo returns.
 * Cancellation may complete the managed task before that happens. */
enum {
    ARC_NET_DNS_CANCELLED_RUNNING = 3,
    ARC_NET_DNS_CANCELLED_CONSUMED = 4,
    ARC_NET_REQUEST_LIMIT = 64
};
static int32_t arc_tls_try_complete(ArcNetRequest* r);
static int64_t arc_tls_socket(int64_t id);
static int32_t arc_tls_want_write(int64_t id);
static void arc_tls_socket_closed(int64_t socket);
static void arc_tls_abort(int64_t id);

static int arc_net_is_tls(int kind) {
    return kind == ARC_NET_TLS_HANDSHAKE || kind == ARC_NET_TLS_SEND || kind == ARC_NET_TLS_RECV;
}

static _Thread_local int32_t net_last_error;
static _Thread_local int32_t net_last_family, net_last_port, net_last_scope;
static _Thread_local unsigned char net_last_addr[16];
static int net_started, net_stopping, net_count;
static arc_mutex_t net_startup_mutex = ARC_MUTEX_INIT;
static ArcNetRequest* net_head;
static ArcNetRequest* net_tail;
static ArcNetRequest* dns_head;
static ArcNetRequest* dns_tail;
static arc_thread_t net_poller;
static arc_thread_t net_dns_worker;
static arc_cond_t net_dns_cv = ARC_COND_INIT;
static int net_poller_started, net_dns_started;
#ifdef _WIN32
static arc_socket_t net_wake = ARC_INVALID_SOCKET;
static struct sockaddr_in net_wake_addr;
#else
static int net_wake[2] = { -1, -1 };
#endif

#ifndef _WIN32
static int32_t arc_net_map_posix(int err) {
    if (err == 0) return 0;
    if (err == EINTR) return 10004;
    if (err == EACCES || err == EPERM) return 10013;
    if (err == EFAULT) return 10014;
    if (err == EINVAL) return 10022;
    if (err == EMFILE || err == ENFILE) return 10024;
    if (err == EWOULDBLOCK || err == EAGAIN) return 10035;
    if (err == EINPROGRESS) return 10036;
    if (err == EALREADY) return 10037;
    if (err == ENOTSOCK) return 10038;
    if (err == EDESTADDRREQ) return 10039;
    if (err == EMSGSIZE) return 10040;
    if (err == EPROTOTYPE) return 10041;
    if (err == ENOPROTOOPT) return 10042;
    if (err == EPROTONOSUPPORT) return 10043;
    if (err == ESOCKTNOSUPPORT) return 10044;
    if (err == EOPNOTSUPP) return 10045;
    if (err == EPFNOSUPPORT) return 10046;
    if (err == EAFNOSUPPORT) return 10047;
    if (err == EADDRINUSE) return 10048;
    if (err == EADDRNOTAVAIL) return 10049;
    if (err == ENETDOWN) return 10050;
    if (err == ENETUNREACH) return 10051;
    if (err == ENETRESET) return 10052;
    if (err == ECONNABORTED) return 10053;
    if (err == ECONNRESET) return 10054;
    if (err == EPIPE) return 10058;
    if (err == ENOBUFS) return 10055;
    if (err == EISCONN) return 10056;
    if (err == ENOTCONN) return 10057;
    if (err == ESHUTDOWN) return 10058;
    if (err == ETIMEDOUT) return 10060;
    if (err == ECONNREFUSED) return 10061;
    if (err == EHOSTDOWN) return 10064;
    if (err == EHOSTUNREACH) return 10065;
    return 10022;
}
#endif

static int32_t arc_net_os_error(void) {
#ifdef _WIN32
    return WSAGetLastError();
#else
    return arc_net_map_posix(errno);
#endif
}

static int32_t arc_net_map_gai(int err) {
#ifdef _WIN32
    if (err == WSAHOST_NOT_FOUND) return 11001;
    if (err == WSATRY_AGAIN) return 11002;
    if (err == WSANO_RECOVERY) return 11003;
    if (err == WSANO_DATA) return 11004;
    return err ? err : 11001;
#else
    if (err == EAI_NONAME) return 11001;
    if (err == EAI_AGAIN) return 11002;
    if (err == EAI_FAIL) return 11003;
#ifdef EAI_NODATA
    if (err == EAI_NODATA) return 11004;
#endif
    return 11001;
#endif
}

static int arc_net_would_block(int32_t error) {
    return error == 10035 || error == 10036 || error == 10037;
}

static void arc_net_set_error(int32_t error) {
    net_last_error = error;
}

int32_t arc_net_last_error(void) {
    return net_last_error;
}

int32_t arc_net_last_family(void) { return net_last_family; }
int32_t arc_net_last_port(void) { return net_last_port; }
int32_t arc_net_last_scope(void) { return net_last_scope; }

void arc_net_last_address(void* buffer_arr) {
    if (!buffer_arr) return;
    uint64_t* slots = (uint64_t*)((char*)buffer_arr + ARC_ARRAY_ELEMENTS_OFFSET);
    int n = net_last_family == 23 ? 16 : 4;
    for (int i = 0; i < n; i++) slots[i] = net_last_addr[i];
}

static int arc_net_set_nonblock(arc_socket_t s) {
#ifdef _WIN32
    u_long mode = 1;
    return ioctlsocket(s, FIONBIO, &mode);
#else
#ifdef SO_NOSIGPIPE
    int no_sigpipe = 1;
    if (setsockopt(s, SOL_SOCKET, SO_NOSIGPIPE, &no_sigpipe, sizeof(no_sigpipe)) != 0) return -1;
#endif
    int flags = fcntl(s, F_GETFL, 0);
    if (flags < 0) return -1;
    return fcntl(s, F_SETFL, flags | O_NONBLOCK);
#endif
}

static void arc_net_close_os(arc_socket_t s) {
    if (s == ARC_INVALID_SOCKET) return;
#ifdef _WIN32
    closesocket(s);
#else
    close(s);
#endif
}

static int arc_net_wakeup_init(void) {
#ifdef _WIN32
    net_wake = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
    if (net_wake == ARC_INVALID_SOCKET) return -1;
    memset(&net_wake_addr, 0, sizeof(net_wake_addr));
    net_wake_addr.sin_family = AF_INET;
    net_wake_addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    net_wake_addr.sin_port = 0;
    if (bind(net_wake, (struct sockaddr*)&net_wake_addr, sizeof(net_wake_addr)) != 0) return -1;
    int len = sizeof(net_wake_addr);
    if (getsockname(net_wake, (struct sockaddr*)&net_wake_addr, &len) != 0) return -1;
    return arc_net_set_nonblock(net_wake);
#else
    if (pipe(net_wake) != 0) return -1;
    fcntl(net_wake[0], F_SETFL, O_NONBLOCK);
    fcntl(net_wake[1], F_SETFL, O_NONBLOCK);
    return 0;
#endif
}

static void arc_net_wakeup(void) {
#ifdef _WIN32
    if (net_wake != ARC_INVALID_SOCKET) {
        char b = 1;
        sendto(net_wake, &b, 1, 0, (struct sockaddr*)&net_wake_addr, sizeof(net_wake_addr));
    }
#else
    if (net_wake[1] >= 0) {
        char b = 1;
        (void)write(net_wake[1], &b, 1);
    }
#endif
}

static void arc_net_drain_wake(void) {
    char buf[32];
#ifdef _WIN32
    while (recv(net_wake, buf, sizeof(buf), 0) > 0) {}
#else
    while (read(net_wake[0], buf, sizeof(buf)) > 0) {}
#endif
}

int32_t arc_net_startup(void) {
    arc_mutex_lock(&net_startup_mutex);
    if (net_started) {
        arc_mutex_unlock(&net_startup_mutex);
        return 0;
    }
#ifdef _WIN32
    WSADATA data;
    int error = WSAStartup(MAKEWORD(2, 2), &data);
    if (error != 0) {
        arc_net_set_error(error);
        arc_mutex_unlock(&net_startup_mutex);
        return -1;
    }
#endif
    net_started = 1;
    arc_mutex_unlock(&net_startup_mutex);
    arc_net_set_error(0);
    return 0;
}

static char* arc_net_to_utf8(void* s) {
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

static int arc_net_fill_addr(int32_t family, void* addr_arr, int32_t port, int32_t scope,
                             struct sockaddr_storage* out, int* out_len) {
    if (addr_arr && arc_array_length(addr_arr) != (family == 23 ? 16 : 4)) return -1;
    memset(out, 0, sizeof(*out));
    if (family == 2) {
        struct sockaddr_in* in = (struct sockaddr_in*)out;
        in->sin_family = AF_INET;
        in->sin_port = htons((uint16_t)port);
        unsigned char bytes[4] = { 0, 0, 0, 0 };
        if (addr_arr) {
            const uint64_t* slots = (const uint64_t*)((char*)addr_arr + ARC_ARRAY_ELEMENTS_OFFSET);
            for (int i = 0; i < 4; i++) bytes[i] = (unsigned char)slots[i];
        }
        memcpy(&in->sin_addr, bytes, 4);
        *out_len = (int)sizeof(*in);
        return 0;
    }
    if (family == 23) {
        struct sockaddr_in6* in6 = (struct sockaddr_in6*)out;
        in6->sin6_family = AF_INET6;
        in6->sin6_port = htons((uint16_t)port);
        in6->sin6_scope_id = (uint32_t)scope;
        unsigned char bytes[16];
        memset(bytes, 0, 16);
        if (addr_arr) {
            const uint64_t* slots = (const uint64_t*)((char*)addr_arr + ARC_ARRAY_ELEMENTS_OFFSET);
            for (int i = 0; i < 16; i++) bytes[i] = (unsigned char)slots[i];
        }
        memcpy(&in6->sin6_addr, bytes, 16);
        *out_len = (int)sizeof(*in6);
        return 0;
    }
    return -1;
}

static void arc_net_store_peer(const struct sockaddr_storage* ss) {
    memset(net_last_addr, 0, 16);
    net_last_scope = 0;
    if (ss->ss_family == AF_INET) {
        const struct sockaddr_in* in = (const struct sockaddr_in*)ss;
        net_last_family = 2;
        net_last_port = ntohs(in->sin_port);
        memcpy(net_last_addr, &in->sin_addr, 4);
    } else if (ss->ss_family == AF_INET6) {
        const struct sockaddr_in6* in6 = (const struct sockaddr_in6*)ss;
        net_last_family = 23;
        net_last_port = ntohs(in6->sin6_port);
        net_last_scope = (int32_t)in6->sin6_scope_id;
        memcpy(net_last_addr, &in6->sin6_addr, 16);
    } else {
        net_last_family = 0;
        net_last_port = 0;
    }
}

static int arc_net_append_addr(char** text, size_t* len, size_t* cap, const char* piece) {
    size_t n = strlen(piece);
    size_t need = *len + n + 2;
    if (need > *cap) {
        size_t next = *cap ? *cap * 2 : 64;
        while (next < need) next *= 2;
        char* grown = (char*)realloc(*text, next);
        if (!grown) return -1;
        *text = grown;
        *cap = next;
    }
    if (*len) (*text)[(*len)++] = '\n';
    memcpy(*text + *len, piece, n);
    *len += n;
    (*text)[*len] = 0;
    return 0;
}

static char* arc_net_resolve_utf8(const char* host, int32_t* error) {
    struct addrinfo hints;
    struct addrinfo* result = NULL;
    memset(&hints, 0, sizeof(hints));
    hints.ai_family = AF_UNSPEC;
    hints.ai_socktype = SOCK_STREAM;
    int rc = getaddrinfo(host, NULL, &hints, &result);
    if (rc != 0) {
        *error = arc_net_map_gai(rc);
        return NULL;
    }
    char* text = NULL;
    size_t len = 0, cap = 0;
    for (struct addrinfo* p = result; p; p = p->ai_next) {
        char buf[INET6_ADDRSTRLEN];
        const char* formatted = NULL;
        if (p->ai_family == AF_INET) {
            formatted = inet_ntop(AF_INET, &((struct sockaddr_in*)p->ai_addr)->sin_addr, buf, sizeof(buf));
        } else if (p->ai_family == AF_INET6) {
            formatted = inet_ntop(AF_INET6, &((struct sockaddr_in6*)p->ai_addr)->sin6_addr, buf, sizeof(buf));
        }
        if (!formatted) continue;
        int duplicate = 0;
        if (text) {
            const char* cursor = text;
            size_t flen = strlen(formatted);
            while (*cursor) {
                const char* nl = strchr(cursor, '\n');
                size_t piece = nl ? (size_t)(nl - cursor) : strlen(cursor);
                if (piece == flen && memcmp(cursor, formatted, flen) == 0) {
                    duplicate = 1;
                    break;
                }
                if (!nl) break;
                cursor = nl + 1;
            }
        }
        if (!duplicate && arc_net_append_addr(&text, &len, &cap, formatted) != 0) {
            freeaddrinfo(result);
            free(text);
            *error = 10055;
            return NULL;
        }
    }
    freeaddrinfo(result);
    if (!text) {
        *error = 11001;
        return NULL;
    }
    *error = 0;
    return text;
}

void* arc_net_resolve(void* host_str) {
    arc_net_set_error(0);
    if (arc_net_startup() != 0) return NULL;
    char* host = arc_net_to_utf8(host_str);
    if (!host) {
        arc_net_set_error(10055);
        return NULL;
    }
    int32_t error = 0;
    char* text = arc_net_resolve_utf8(host, &error);
    free(host);
    if (!text) {
        arc_net_set_error(error);
        return NULL;
    }
    void* result = arc_str_new(text, (intptr_t)strlen(text), "<net>");
    free(text);
    return result;
}

int64_t arc_net_socket(int32_t family, int32_t type, int32_t protocol) {
    arc_net_set_error(0);
    if (arc_net_startup() != 0) return -1;
    int af = family == 23 ? AF_INET6 : AF_INET;
    int st = type == 2 ? SOCK_DGRAM : SOCK_STREAM;
    int proto = protocol;
    if (proto == 0) proto = st == SOCK_DGRAM ? IPPROTO_UDP : IPPROTO_TCP;
    arc_socket_t s = socket(af, st, proto);
    if (s == ARC_INVALID_SOCKET) {
        arc_net_set_error(arc_net_os_error());
        return -1;
    }
    if (family == 23) {
        int off = 0;
        setsockopt(s, IPPROTO_IPV6, IPV6_V6ONLY, (const char*)&off, sizeof(off));
    }
    int reuse = 1;
    setsockopt(s, SOL_SOCKET, SO_REUSEADDR, (const char*)&reuse, sizeof(reuse));
    if (arc_net_set_nonblock(s) != 0) {
        arc_net_set_error(arc_net_os_error());
        arc_net_close_os(s);
        return -1;
    }
    return (int64_t)s;
}

int32_t arc_net_close(int64_t handle) {
    arc_net_set_error(0);
    if (handle < 0) return 0;
    /* The caller holds the scheduler lock. Retire pending requests before
     * releasing a handle that the operating system may immediately reuse. */
    ArcNetRequest* prev = NULL;
    ArcNetRequest* r = net_head;
    while (r) {
        ArcNetRequest* next = r->next;
        if ((arc_net_is_tls(r->kind) ? arc_tls_socket(r->handle) : r->handle) == handle) {
            if (prev) prev->next = next;
            else net_head = next;
            if (net_tail == r) net_tail = prev;
            r->next = NULL;
            r->state = 2;
            r->error = 10053;
            r->result = -1;
        } else {
            prev = r;
        }
        r = next;
    }
    arc_tls_socket_closed(handle);
    arc_net_close_os((arc_socket_t)handle);
    arc_net_wakeup();
    arc_sched_notify_all();
    return 0;
}

int32_t arc_net_bind(int64_t handle, int32_t family, void* addr_arr, int32_t port, int32_t scope) {
    arc_net_set_error(0);
    struct sockaddr_storage ss;
    int len = 0;
    if (arc_net_fill_addr(family, addr_arr, port, scope, &ss, &len) != 0) {
        arc_net_set_error(10047);
        return -1;
    }
    if (bind((arc_socket_t)handle, (struct sockaddr*)&ss, len) != 0) {
        arc_net_set_error(arc_net_os_error());
        return -1;
    }
    return 0;
}

int32_t arc_net_listen(int64_t handle, int32_t backlog) {
    arc_net_set_error(0);
    if (listen((arc_socket_t)handle, backlog) != 0) {
        arc_net_set_error(arc_net_os_error());
        return -1;
    }
    return 0;
}

int32_t arc_net_shutdown(int64_t handle, int32_t how) {
    arc_net_set_error(0);
    int mode = how == 0 ? 0 : how == 1 ? 1 : 2;
#ifdef _WIN32
    int sd = mode == 0 ? SD_RECEIVE : mode == 1 ? SD_SEND : SD_BOTH;
    if (shutdown((arc_socket_t)handle, sd) != 0) {
#else
    int sd = mode == 0 ? SHUT_RD : mode == 1 ? SHUT_WR : SHUT_RDWR;
    if (shutdown((arc_socket_t)handle, sd) != 0) {
#endif
        arc_net_set_error(arc_net_os_error());
        return -1;
    }
    return 0;
}

static int32_t arc_net_wait_ready(int64_t handle, int events) {
#ifdef _WIN32
    WSAPOLLFD fd;
    fd.fd = (SOCKET)handle;
    fd.events = (SHORT)events;
    fd.revents = 0;
    int rc = WSAPoll(&fd, 1, -1);
#else
    struct pollfd fd;
    fd.fd = (int)handle;
    fd.events = (short)events;
    fd.revents = 0;
    int rc = poll(&fd, 1, -1);
#endif
    if (rc < 0) return arc_net_os_error();
    return 0;
}

int32_t arc_net_connect(int64_t handle, int32_t family, void* addr_arr, int32_t port, int32_t scope) {
    arc_net_set_error(0);
    struct sockaddr_storage ss;
    int len = 0;
    if (arc_net_fill_addr(family, addr_arr, port, scope, &ss, &len) != 0) {
        arc_net_set_error(10047);
        return -1;
    }
    int rc = connect((arc_socket_t)handle, (struct sockaddr*)&ss, len);
    if (rc == 0) return 0;
    int32_t error = arc_net_os_error();
    if (!arc_net_would_block(error)
#ifdef _WIN32
        && error != WSAEWOULDBLOCK
#endif
        ) {
        arc_net_set_error(error);
        return -1;
    }
#ifdef _WIN32
    int32_t wait = arc_net_wait_ready(handle, POLLWRNORM);
#else
    int32_t wait = arc_net_wait_ready(handle, POLLOUT);
#endif
    if (wait) {
        arc_net_set_error(wait);
        return -1;
    }
    int soerr = 0;
#ifdef _WIN32
    int slen = sizeof(soerr);
    getsockopt((SOCKET)handle, SOL_SOCKET, SO_ERROR, (char*)&soerr, &slen);
#else
    socklen_t slen = sizeof(soerr);
    getsockopt((int)handle, SOL_SOCKET, SO_ERROR, &soerr, &slen);
    soerr = arc_net_map_posix(soerr);
#endif
    if (soerr) {
        arc_net_set_error(soerr);
        return -1;
    }
    return 0;
}

int64_t arc_net_accept(int64_t handle) {
    arc_net_set_error(0);
    for (;;) {
        struct sockaddr_storage ss;
#ifdef _WIN32
        int len = sizeof(ss);
        arc_socket_t client = accept((SOCKET)handle, (struct sockaddr*)&ss, &len);
#else
        socklen_t len = sizeof(ss);
        arc_socket_t client = accept((int)handle, (struct sockaddr*)&ss, &len);
#endif
        if (client != ARC_INVALID_SOCKET) {
            if (arc_net_set_nonblock(client) != 0) {
                arc_net_set_error(arc_net_os_error());
                arc_net_close_os(client);
                return -1;
            }
            arc_net_store_peer(&ss);
            return (int64_t)client;
        }
        int32_t error = arc_net_os_error();
        if (!arc_net_would_block(error)) {
            arc_net_set_error(error);
            return -1;
        }
#ifdef _WIN32
        int32_t wait = arc_net_wait_ready(handle, POLLRDNORM);
#else
        int32_t wait = arc_net_wait_ready(handle, POLLIN);
#endif
        if (wait) {
            arc_net_set_error(wait);
            return -1;
        }
    }
}

static int32_t arc_net_copy_from_array(void* array, int32_t offset, int32_t count, unsigned char* dest) {
    const uint64_t* slots = (const uint64_t*)((char*)array + ARC_ARRAY_ELEMENTS_OFFSET);
    for (int i = 0; i < count; i++) dest[i] = (unsigned char)slots[offset + i];
    return count;
}

static void arc_net_copy_to_array(void* array, int32_t offset, int32_t count, const unsigned char* src) {
    uint64_t* slots = (uint64_t*)((char*)array + ARC_ARRAY_ELEMENTS_OFFSET);
    for (int i = 0; i < count; i++) slots[offset + i] = src[i];
}

int32_t arc_net_send(int64_t handle, void* buffer, int32_t offset, int32_t count) {
    arc_net_set_error(0);
    if (!arc_byte_range_valid(buffer, offset, count)) {
        arc_net_set_error(10022);
        return -1;
    }
    unsigned char* tmp = (unsigned char*)malloc(count > 0 ? (size_t)count : 1);
    if (!tmp) {
        arc_net_set_error(10055);
        return -1;
    }
    arc_net_copy_from_array(buffer, offset, count, tmp);
    int sent = 0;
    while (sent < count) {
#ifdef _WIN32
        int n = send((SOCKET)handle, (const char*)tmp + sent, count - sent, 0);
#else
        int n = (int)send((int)handle, tmp + sent, (size_t)(count - sent), ARC_NET_SEND_FLAGS);
#endif
        if (n > 0) {
            sent += n;
            continue;
        }
        int32_t error = n == 0 ? 10054 : arc_net_os_error();
        if (arc_net_would_block(error)) {
#ifdef _WIN32
            int32_t wait = arc_net_wait_ready(handle, POLLWRNORM);
#else
            int32_t wait = arc_net_wait_ready(handle, POLLOUT);
#endif
            if (wait) {
                free(tmp);
                arc_net_set_error(wait);
                return -1;
            }
            continue;
        }
        free(tmp);
        arc_net_set_error(error);
        return -1;
    }
    free(tmp);
    return sent;
}

int32_t arc_net_recv(int64_t handle, void* buffer, int32_t offset, int32_t count) {
    arc_net_set_error(0);
    if (!arc_byte_range_valid(buffer, offset, count)) {
        arc_net_set_error(10022);
        return -1;
    }
    unsigned char* tmp = (unsigned char*)malloc(count > 0 ? (size_t)count : 1);
    if (!tmp) {
        arc_net_set_error(10055);
        return -1;
    }
    for (;;) {
#ifdef _WIN32
        int n = recv((SOCKET)handle, (char*)tmp, count, 0);
#else
        int n = (int)recv((int)handle, tmp, (size_t)count, 0);
#endif
        if (n >= 0) {
            if (n > 0) arc_net_copy_to_array(buffer, offset, n, tmp);
            free(tmp);
            return n;
        }
        int32_t error = arc_net_os_error();
        if (arc_net_would_block(error)) {
#ifdef _WIN32
            int32_t wait = arc_net_wait_ready(handle, POLLRDNORM);
#else
            int32_t wait = arc_net_wait_ready(handle, POLLIN);
#endif
            if (wait) {
                free(tmp);
                arc_net_set_error(wait);
                return -1;
            }
            continue;
        }
        free(tmp);
        arc_net_set_error(error);
        return -1;
    }
}

int32_t arc_net_sendto(int64_t handle, void* buffer, int32_t offset, int32_t count,
                       int32_t family, void* addr_arr, int32_t port, int32_t scope) {
    arc_net_set_error(0);
    if (!arc_byte_range_valid(buffer, offset, count)) {
        arc_net_set_error(10022);
        return -1;
    }
    struct sockaddr_storage ss;
    int len = 0;
    if (arc_net_fill_addr(family, addr_arr, port, scope, &ss, &len) != 0) {
        arc_net_set_error(10047);
        return -1;
    }
    unsigned char* tmp = (unsigned char*)malloc(count > 0 ? (size_t)count : 1);
    if (!tmp) {
        arc_net_set_error(10055);
        return -1;
    }
    arc_net_copy_from_array(buffer, offset, count, tmp);
    for (;;) {
#ifdef _WIN32
        int n = sendto((SOCKET)handle, (const char*)tmp, count, 0, (struct sockaddr*)&ss, len);
#else
        int n = (int)sendto((int)handle, tmp, (size_t)count, ARC_NET_SEND_FLAGS, (struct sockaddr*)&ss, (socklen_t)len);
#endif
        if (n >= 0) {
            free(tmp);
            return n;
        }
        int32_t error = arc_net_os_error();
        if (arc_net_would_block(error)) {
#ifdef _WIN32
            int32_t wait = arc_net_wait_ready(handle, POLLWRNORM);
#else
            int32_t wait = arc_net_wait_ready(handle, POLLOUT);
#endif
            if (wait) {
                free(tmp);
                arc_net_set_error(wait);
                return -1;
            }
            continue;
        }
        free(tmp);
        arc_net_set_error(error);
        return -1;
    }
}

int32_t arc_net_recvfrom(int64_t handle, void* buffer, int32_t offset, int32_t count) {
    arc_net_set_error(0);
    if (!arc_byte_range_valid(buffer, offset, count)) {
        arc_net_set_error(10022);
        return -1;
    }
    unsigned char* tmp = (unsigned char*)malloc(count > 0 ? (size_t)count : 1);
    if (!tmp) {
        arc_net_set_error(10055);
        return -1;
    }
    for (;;) {
        struct sockaddr_storage ss;
#ifdef _WIN32
        int len = sizeof(ss);
        int n = recvfrom((SOCKET)handle, (char*)tmp, count, 0, (struct sockaddr*)&ss, &len);
#else
        socklen_t len = sizeof(ss);
        int n = (int)recvfrom((int)handle, tmp, (size_t)count, 0, (struct sockaddr*)&ss, &len);
#endif
        if (n >= 0) {
            if (n > 0) arc_net_copy_to_array(buffer, offset, n, tmp);
            arc_net_store_peer(&ss);
            free(tmp);
            return n;
        }
        int32_t error = arc_net_os_error();
        if (arc_net_would_block(error)) {
#ifdef _WIN32
            int32_t wait = arc_net_wait_ready(handle, POLLRDNORM);
#else
            int32_t wait = arc_net_wait_ready(handle, POLLIN);
#endif
            if (wait) {
                free(tmp);
                arc_net_set_error(wait);
                return -1;
            }
            continue;
        }
        free(tmp);
        arc_net_set_error(error);
        return -1;
    }
}

int32_t arc_net_getsockname(int64_t handle) {
    arc_net_set_error(0);
    struct sockaddr_storage ss;
#ifdef _WIN32
    int len = sizeof(ss);
    if (getsockname((SOCKET)handle, (struct sockaddr*)&ss, &len) != 0) {
#else
    socklen_t len = sizeof(ss);
    if (getsockname((int)handle, (struct sockaddr*)&ss, &len) != 0) {
#endif
        arc_net_set_error(arc_net_os_error());
        return -1;
    }
    arc_net_store_peer(&ss);
    return 0;
}

int32_t arc_net_getpeername(int64_t handle) {
    arc_net_set_error(0);
    struct sockaddr_storage ss;
#ifdef _WIN32
    int len = sizeof(ss);
    if (getpeername((SOCKET)handle, (struct sockaddr*)&ss, &len) != 0) {
#else
    socklen_t len = sizeof(ss);
    if (getpeername((int)handle, (struct sockaddr*)&ss, &len) != 0) {
#endif
        arc_net_set_error(arc_net_os_error());
        return -1;
    }
    arc_net_store_peer(&ss);
    return 0;
}

static int32_t arc_net_try_complete(ArcNetRequest* r) {
    if (r->kind == ARC_NET_DNS) return 0;
    if (r->kind == ARC_NET_TLS_HANDSHAKE || r->kind == ARC_NET_TLS_SEND || r->kind == ARC_NET_TLS_RECV)
        return arc_tls_try_complete(r);
    arc_socket_t s = (arc_socket_t)r->handle;
    if (r->kind == ARC_NET_CONNECT) {
        struct sockaddr_storage ss;
        int len = 0;
        /* Address bytes were snapshotted into r->addr. */
        void* fake = NULL;
        (void)fake;
        memset(&ss, 0, sizeof(ss));
        if (r->family == 2) {
            struct sockaddr_in* in = (struct sockaddr_in*)&ss;
            in->sin_family = AF_INET;
            in->sin_port = htons((uint16_t)r->port);
            memcpy(&in->sin_addr, r->addr, 4);
            len = (int)sizeof(*in);
        } else {
            struct sockaddr_in6* in6 = (struct sockaddr_in6*)&ss;
            in6->sin6_family = AF_INET6;
            in6->sin6_port = htons((uint16_t)r->port);
            in6->sin6_scope_id = (uint32_t)r->scope;
            memcpy(&in6->sin6_addr, r->addr, 16);
            len = (int)sizeof(*in6);
        }
        if (r->started) {
#ifdef _WIN32
            WSAPOLLFD fd = { s, POLLWRNORM, 0 };
            int ready = WSAPoll(&fd, 1, 0);
#else
            struct pollfd fd = { s, POLLOUT, 0 };
            int ready = poll(&fd, 1, 0);
#endif
            if (ready == 0) return 0;
            if (ready < 0) {
                r->error = arc_net_os_error();
                r->result = -1;
                return 1;
            }
            int soerr = 0;
#ifdef _WIN32
            int slen = sizeof(soerr);
            if (getsockopt(s, SOL_SOCKET, SO_ERROR, (char*)&soerr, &slen) != 0) soerr = arc_net_os_error();
#else
            socklen_t slen = sizeof(soerr);
            if (getsockopt(s, SOL_SOCKET, SO_ERROR, &soerr, &slen) != 0) soerr = arc_net_os_error();
            else soerr = arc_net_map_posix(soerr);
#endif
            if (soerr == 0) {
                r->result = 0;
                r->error = 0;
                return 1;
            }
            if (arc_net_would_block(soerr)) return 0;
            r->error = soerr;
            r->result = -1;
            return 1;
        }
        int rc = connect(s, (struct sockaddr*)&ss, len);
        if (rc == 0) {
            r->result = 0;
            r->error = 0;
            return 1;
        }
        int32_t error = arc_net_os_error();
        if (arc_net_would_block(error) || error == 10056) {
            if (error == 10056) {
                r->result = 0;
                r->error = 0;
                return 1;
            }
            r->started = 1;
            return 0;
        }
        r->error = error;
        r->result = -1;
        return 1;
    }
    if (r->kind == ARC_NET_ACCEPT) {
        struct sockaddr_storage ss;
#ifdef _WIN32
        int len = sizeof(ss);
        arc_socket_t client = accept(s, (struct sockaddr*)&ss, &len);
#else
        socklen_t len = sizeof(ss);
        arc_socket_t client = accept(s, (struct sockaddr*)&ss, &len);
#endif
        if (client != ARC_INVALID_SOCKET) {
            if (arc_net_set_nonblock(client) != 0) {
                r->error = arc_net_os_error();
                r->result = -1;
                arc_net_close_os(client);
                return 1;
            }
            r->result = (int32_t)client;
            r->handle = (int64_t)client;
            r->error = 0;
            if (ss.ss_family == AF_INET) {
                r->family = 2;
                r->port = ntohs(((struct sockaddr_in*)&ss)->sin_port);
                memcpy(r->addr, &((struct sockaddr_in*)&ss)->sin_addr, 4);
            } else {
                r->family = 23;
                r->port = ntohs(((struct sockaddr_in6*)&ss)->sin6_port);
                r->scope = (int32_t)((struct sockaddr_in6*)&ss)->sin6_scope_id;
                memcpy(r->addr, &((struct sockaddr_in6*)&ss)->sin6_addr, 16);
            }
            return 1;
        }
        int32_t error = arc_net_os_error();
        if (arc_net_would_block(error)) return 0;
        r->error = error;
        r->result = -1;
        return 1;
    }
    if (r->kind == ARC_NET_SEND || r->kind == ARC_NET_SENDTO) {
        int n;
        if (r->kind == ARC_NET_SEND) {
#ifdef _WIN32
            n = send(s, (const char*)r->bytes + r->offset, r->count - r->offset, 0);
#else
            n = (int)send(s, r->bytes + r->offset, (size_t)(r->count - r->offset), ARC_NET_SEND_FLAGS);
#endif
        } else {
            struct sockaddr_storage ss;
            int len = 0;
            memset(&ss, 0, sizeof(ss));
            if (r->family == 2) {
                struct sockaddr_in* in = (struct sockaddr_in*)&ss;
                in->sin_family = AF_INET;
                in->sin_port = htons((uint16_t)r->port);
                memcpy(&in->sin_addr, r->addr, 4);
                len = (int)sizeof(*in);
            } else {
                struct sockaddr_in6* in6 = (struct sockaddr_in6*)&ss;
                in6->sin6_family = AF_INET6;
                in6->sin6_port = htons((uint16_t)r->port);
                in6->sin6_scope_id = (uint32_t)r->scope;
                memcpy(&in6->sin6_addr, r->addr, 16);
                len = (int)sizeof(*in6);
            }
#ifdef _WIN32
            n = sendto(s, (const char*)r->bytes, r->count, 0, (struct sockaddr*)&ss, len);
#else
            n = (int)sendto(s, r->bytes, (size_t)r->count, ARC_NET_SEND_FLAGS, (struct sockaddr*)&ss, (socklen_t)len);
#endif
        }
        if (n >= 0 && (n > 0 || r->count == 0)) {
            if (r->kind == ARC_NET_SENDTO) {
                r->result = n;
                r->error = 0;
                return 1;
            }
            r->offset += n;
            if (r->offset >= r->count) {
                r->result = r->count;
                r->error = 0;
                return 1;
            }
            return 0;
        }
        int32_t error = n == 0 ? 10054 : arc_net_os_error();
        if (arc_net_would_block(error)) return 0;
        r->error = error;
        r->result = -1;
        return 1;
    }
    if (r->kind == ARC_NET_RECV || r->kind == ARC_NET_RECVFROM) {
        int n;
        struct sockaddr_storage ss;
        if (r->kind == ARC_NET_RECV) {
#ifdef _WIN32
            n = recv(s, (char*)r->bytes, r->count, 0);
#else
            n = (int)recv(s, r->bytes, (size_t)r->count, 0);
#endif
        } else {
#ifdef _WIN32
            int len = sizeof(ss);
            n = recvfrom(s, (char*)r->bytes, r->count, 0, (struct sockaddr*)&ss, &len);
#else
            socklen_t len = sizeof(ss);
            n = (int)recvfrom(s, r->bytes, (size_t)r->count, 0, (struct sockaddr*)&ss, &len);
#endif
        }
        if (n >= 0) {
            r->result = n;
            r->error = 0;
            if (r->kind == ARC_NET_RECVFROM) {
                if (ss.ss_family == AF_INET) {
                    r->family = 2;
                    r->port = ntohs(((struct sockaddr_in*)&ss)->sin_port);
                    memcpy(r->addr, &((struct sockaddr_in*)&ss)->sin_addr, 4);
                } else if (ss.ss_family == AF_INET6) {
                    r->family = 23;
                    r->port = ntohs(((struct sockaddr_in6*)&ss)->sin6_port);
                    r->scope = (int32_t)((struct sockaddr_in6*)&ss)->sin6_scope_id;
                    memcpy(r->addr, &((struct sockaddr_in6*)&ss)->sin6_addr, 16);
                }
            }
            return 1;
        }
        int32_t error = arc_net_os_error();
        if (arc_net_would_block(error)) return 0;
        r->error = error;
        r->result = -1;
        return 1;
    }
    r->error = 10022;
    r->result = -1;
    return 1;
}

static void arc_net_unlink(ArcNetRequest** head, ArcNetRequest** tail, ArcNetRequest* prev, ArcNetRequest* r) {
    if (prev) prev->next = r->next;
    else *head = r->next;
    if (*tail == r) *tail = prev;
    r->next = NULL;
}

#ifdef _WIN32
static DWORD WINAPI arc_net_poll_thread(void* unused)
#else
static void* arc_net_poll_thread(void* unused)
#endif
{
    (void)unused;
    for (;;) {
        arc_sched_lock();
        while (!net_stopping && !net_head) {
            arc_sched_unlock();
#ifdef _WIN32
            WSAPOLLFD fd;
            fd.fd = net_wake;
            fd.events = POLLRDNORM;
            fd.revents = 0;
            WSAPoll(&fd, 1, 50);
#else
            struct pollfd fd;
            fd.fd = net_wake[0];
            fd.events = POLLIN;
            fd.revents = 0;
            poll(&fd, 1, 50);
#endif
            arc_net_drain_wake();
            arc_sched_lock();
        }
        if (net_stopping && !net_head) {
            arc_sched_unlock();
            break;
        }
#ifdef _WIN32
        WSAPOLLFD fds[ARC_NET_REQUEST_LIMIT + 1] = {0};
#else
        struct pollfd fds[ARC_NET_REQUEST_LIMIT + 1] = {0};
#endif
        int nfd = 0;
        for (ArcNetRequest* p = net_head; p; p = p->next) {
            int64_t handle = p->handle;
            int tls = p->kind == ARC_NET_TLS_HANDSHAKE || p->kind == ARC_NET_TLS_SEND || p->kind == ARC_NET_TLS_RECV;
            if (tls) handle = arc_tls_socket(p->handle);
            /* A TLS socket stays writable after the last flight is sent. Waiting
             * on write readiness as well would busy-loop the poller until the
             * peer answered, so wait on the direction the session still needs. */
            int want_write = p->kind == ARC_NET_CONNECT || p->kind == ARC_NET_SEND || p->kind == ARC_NET_SENDTO
                || (tls && arc_tls_want_write(p->handle));
#ifdef _WIN32
            fds[nfd].fd = (SOCKET)handle;
            fds[nfd].events = want_write ? POLLWRNORM : POLLRDNORM;
#else
            fds[nfd].fd = (int)handle;
            fds[nfd].events = want_write ? POLLOUT : POLLIN;
#endif
            nfd++;
        }
#ifdef _WIN32
        fds[nfd].fd = net_wake;
        fds[nfd].events = POLLRDNORM;
#else
        fds[nfd].fd = net_wake[0];
        fds[nfd].events = POLLIN;
#endif
        arc_sched_unlock();
#ifdef _WIN32
        WSAPoll(fds, (ULONG)nfd + 1, 50);
#else
        poll(fds, (nfds_t)nfd + 1, 50);
#endif
        arc_net_drain_wake();
        arc_sched_lock();
        ArcNetRequest* prev = NULL;
        ArcNetRequest* p = net_head;
        while (p) {
            ArcNetRequest* next = p->next;
            if (p->state == 0 && arc_net_try_complete(p)) {
                p->state = 2;
                arc_net_unlink(&net_head, &net_tail, prev, p);
                /* Completed records stay allocated until Finish. They are
                 * no longer on the pending list, so keep them reachable
                 * through the request identity returned at submit. */
            } else {
                prev = p;
            }
            p = next;
        }
        arc_sched_notify_all();
        arc_sched_unlock();
    }
    return 0;
}

#ifdef _WIN32
static DWORD WINAPI arc_net_dns_thread(void* unused)
#else
static void* arc_net_dns_thread(void* unused)
#endif
{
    (void)unused;
    for (;;) {
        arc_sched_lock();
        while (!net_stopping && !dns_head)
            arc_cond_wait(&net_dns_cv, &g_sched_mutex);
        if (!dns_head) {
            arc_sched_unlock();
            break;
        }
        ArcNetRequest* r = dns_head;
        dns_head = r->next;
        if (!dns_head) dns_tail = NULL;
        r->next = NULL;
        r->state = 1;
        char* host = r->text;
        r->text = NULL;
        arc_sched_unlock();
        int32_t error = 0;
        char* text = host ? arc_net_resolve_utf8(host, &error) : NULL;
        free(host);
        arc_sched_lock();
        if (r->state == ARC_NET_DNS_CANCELLED_CONSUMED) {
            free(text);
            free(r);
            net_count--;
        } else if (r->state == ARC_NET_DNS_CANCELLED_RUNNING || net_stopping) {
            free(text);
            r->error = -1;
            r->result = -1;
            r->state = 2;
        } else {
            r->text = text;
            r->error = text ? 0 : error;
            r->result = text ? 0 : -1;
            r->state = 2;
        }
        arc_sched_notify_all();
        arc_sched_unlock();
    }
    return 0;
}

static int arc_net_ensure_workers(void) {
    if (!net_poller_started) {
        if (arc_net_wakeup_init() != 0) return -1;
#ifdef _WIN32
        net_poller = CreateThread(NULL, 0, arc_net_poll_thread, NULL, 0, NULL);
        if (!net_poller) return -1;
#else
        if (pthread_create(&net_poller, NULL, arc_net_poll_thread, NULL)) return -1;
#endif
        net_poller_started = 1;
    }
    if (!net_dns_started) {
#ifdef _WIN32
        net_dns_worker = CreateThread(NULL, 0, arc_net_dns_thread, NULL, 0, NULL);
        if (!net_dns_worker) return -1;
#else
        if (pthread_create(&net_dns_worker, NULL, arc_net_dns_thread, NULL)) return -1;
#endif
        net_dns_started = 1;
    }
    return 0;
}

int64_t arc_net_submit(int64_t handle, int32_t kind, void* buffer, int32_t offset, int32_t count,
                       int32_t family, void* addr_arr, int32_t port, int32_t scope) {
    if (net_stopping || net_count >= ARC_NET_REQUEST_LIMIT) return 0;
    if ((kind == ARC_NET_SEND || kind == ARC_NET_SENDTO || kind == ARC_NET_RECV || kind == ARC_NET_RECVFROM
            || kind == ARC_NET_TLS_SEND || kind == ARC_NET_TLS_RECV)
        && !arc_byte_range_valid(buffer, offset, count)) return 0;
    if (addr_arr && arc_array_length(addr_arr) != (family == 23 ? 16 : 4)) return 0;
    if (arc_net_is_tls(kind)) {
        for (ArcNetRequest* p = net_head; p; p = p->next)
            if (arc_net_is_tls(p->kind) && p->handle == handle) return 0;
    }
    if (arc_net_startup() != 0) return 0;
    if (arc_net_ensure_workers() != 0) return 0;
    size_t bytes = 0;
    if ((kind == ARC_NET_SEND || kind == ARC_NET_SENDTO || kind == ARC_NET_RECV || kind == ARC_NET_RECVFROM
            || kind == ARC_NET_TLS_SEND || kind == ARC_NET_TLS_RECV) && count > 0)
        bytes = (size_t)count;
    ArcNetRequest* r = (ArcNetRequest*)calloc(1, sizeof(*r) + bytes);
    if (!r) return 0;
    r->handle = handle;
    r->kind = kind;
    r->count = count;
    r->offset = 0;
    r->family = family;
    r->port = port;
    r->scope = scope;
    r->addr_len = family == 23 ? 16 : 4;
    if (addr_arr) {
        const uint64_t* slots = (const uint64_t*)((char*)addr_arr + ARC_ARRAY_ELEMENTS_OFFSET);
        for (int i = 0; i < r->addr_len; i++) r->addr[i] = (unsigned char)slots[i];
    }
    if ((kind == ARC_NET_SEND || kind == ARC_NET_SENDTO || kind == ARC_NET_TLS_SEND) && buffer && count > 0)
        arc_net_copy_from_array(buffer, offset, count, r->bytes);
    if (kind == ARC_NET_DNS) {
        r->text = arc_net_to_utf8(buffer);
        if (!r->text) {
            free(r);
            return 0;
        }
        if (dns_tail) dns_tail->next = r;
        else dns_head = r;
        dns_tail = r;
        net_count++;
        arc_cond_broadcast(&net_dns_cv);
        return (int64_t)(intptr_t)r;
    }
    if (arc_net_try_complete(r)) {
        r->state = 2;
        net_count++;
        return (int64_t)(intptr_t)r;
    }
    r->state = 0;
    if (net_tail) net_tail->next = r;
    else net_head = r;
    net_tail = r;
    net_count++;
    arc_net_wakeup();
    return (int64_t)(intptr_t)r;
}

void arc_net_cancel(int64_t id) {
    ArcNetRequest* r = (ArcNetRequest*)(intptr_t)id;
    if (r && r->kind == ARC_NET_DNS && r->state == 1) {
        r->state = ARC_NET_DNS_CANCELLED_RUNNING;
        r->error = -1;
        arc_sched_notify_all();
        return;
    }
    if (!r || r->state != 0) return;
    if (r->kind == ARC_NET_DNS) {
        ArcNetRequest* prev = NULL;
        for (ArcNetRequest* p = dns_head; p; p = p->next) {
            if (p == r) {
                arc_net_unlink(&dns_head, &dns_tail, prev, r);
                r->state = 2;
                r->error = -1;
                arc_sched_notify_all();
                return;
            }
            prev = p;
        }
        return;
    }
    ArcNetRequest* prev = NULL;
    for (ArcNetRequest* p = net_head; p; p = p->next) {
        if (p == r) {
            arc_net_unlink(&net_head, &net_tail, prev, r);
            if (arc_net_is_tls(r->kind)) arc_tls_abort(r->handle);
            r->state = 2;
            r->error = -1;
            arc_sched_notify_all();
            arc_net_wakeup();
            return;
        }
        prev = p;
    }
}

int32_t arc_net_status(int64_t id) {
    ArcNetRequest* r = (ArcNetRequest*)(intptr_t)id;
    return r->state == 2 || r->state == ARC_NET_DNS_CANCELLED_RUNNING ? r->error : -2;
}

int32_t arc_net_finish(int64_t id, void* buffer, int32_t offset) {
    ArcNetRequest* r = (ArcNetRequest*)(intptr_t)id;
    int result = r->result;
    if ((r->kind == ARC_NET_RECV || r->kind == ARC_NET_RECVFROM || r->kind == ARC_NET_TLS_RECV) && result > 0 && buffer)
        arc_net_copy_to_array(buffer, offset, result, r->bytes);
    if (r->kind == ARC_NET_ACCEPT || r->kind == ARC_NET_RECVFROM) {
        net_last_family = r->family;
        net_last_port = r->port;
        net_last_scope = r->scope;
        memcpy(net_last_addr, r->addr, 16);
        if (r->kind == ARC_NET_ACCEPT) result = (int32_t)r->handle;
    }
    free(r->text);
    free(r);
    net_count--;
    return result;
}

void* arc_net_finish_text(int64_t id) {
    ArcNetRequest* r = (ArcNetRequest*)(intptr_t)id;
    if (r->state == ARC_NET_DNS_CANCELLED_RUNNING) {
        r->state = ARC_NET_DNS_CANCELLED_CONSUMED;
        return NULL;
    }
    void* text = NULL;
    if (r->error == 0 && r->text) text = arc_str_new(r->text, (intptr_t)strlen(r->text), "<net>");
    free(r->text);
    free(r);
    net_count--;
    return text;
}

int64_t arc_net_finish_handle(int64_t id) {
    ArcNetRequest* r = (ArcNetRequest*)(intptr_t)id;
    int64_t handle = r->kind == ARC_NET_ACCEPT ? r->handle : r->result;
    net_last_family = r->family;
    net_last_port = r->port;
    net_last_scope = r->scope;
    memcpy(net_last_addr, r->addr, 16);
    free(r->text);
    free(r);
    net_count--;
    return handle;
}

void arc_net_stop(void) {
    net_stopping = 1;
    while (net_head) arc_net_cancel((int64_t)(intptr_t)net_head);
    while (dns_head) {
        ArcNetRequest* r = dns_head;
        dns_head = r->next;
        r->state = 2;
        r->error = -1;
    }
    dns_tail = NULL;
    arc_cond_broadcast(&net_dns_cv);
    arc_net_wakeup();
    arc_sched_unlock();
    if (net_poller_started) {
#ifdef _WIN32
        WaitForSingleObject(net_poller, INFINITE);
        CloseHandle(net_poller);
#else
        pthread_join(net_poller, NULL);
#endif
    }
    if (net_dns_started) {
#ifdef _WIN32
        WaitForSingleObject(net_dns_worker, INFINITE);
        CloseHandle(net_dns_worker);
#else
        pthread_join(net_dns_worker, NULL);
#endif
    }
    arc_sched_lock();
    arc_mutex_lock(&net_startup_mutex);
#ifdef _WIN32
    if (net_wake != ARC_INVALID_SOCKET) {
        closesocket(net_wake);
        net_wake = ARC_INVALID_SOCKET;
    }
    if (net_started) WSACleanup();
#else
    if (net_wake[0] >= 0) close(net_wake[0]);
    if (net_wake[1] >= 0) close(net_wake[1]);
    net_wake[0] = net_wake[1] = -1;
#endif
    net_poller_started = 0;
    net_dns_started = 0;
    net_started = 0;
    arc_mutex_unlock(&net_startup_mutex);
    net_stopping = 0;
}

void arc_net_shutdown_runtime(void) {
    arc_net_stop();
}
