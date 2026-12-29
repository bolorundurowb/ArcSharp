/* M20 TLS client: Schannel on Windows, OpenSSL on Linux and macOS.
 * Sessions stay in a native table. Handshake, read and write are driven by
 * the socket poller so the cooperative scheduler is not blocked. */

#define ARC_TLS_MAX 32
#define ARC_TLS_IO 16384

#ifdef _WIN32
#define SECURITY_WIN32
#include <security.h>
#include <schannel.h>
#include <wincrypt.h>
#endif

typedef struct ArcTlsSession {
    int used;
    int ready;
    int failed;
    int32_t error;
    int64_t socket;
    char* host;
    unsigned char* enc;
    int enc_len;
    int enc_cap;
    unsigned char* app;
    int app_len;
    int app_off;
    unsigned char* out;
    int out_len;
    int out_off;
    int hs_started;
    int hs_complete;
    int pending_plain;
#ifdef _WIN32
    CredHandle cred;
    CtxtHandle ctx;
    int cred_ok;
    int ctx_ok;
    SecPkgContext_StreamSizes sizes;
#else
    void* ssl_ctx;
    void* ssl;
#endif
} ArcTlsSession;

static ArcTlsSession tls_sessions[ARC_TLS_MAX];

#ifdef _WIN32
static int arc_tls_send_raw(int64_t socket, const unsigned char* data, int count, int* sent) {
    int total = 0;
    while (total < count) {
#ifdef _WIN32
        int n = send((SOCKET)socket, (const char*)data + total, count - total, 0);
#else
        int n = (int)send((int)socket, data + total, (size_t)(count - total), ARC_NET_SEND_FLAGS);
#endif
        if (n > 0) {
            total += n;
            continue;
        }
        int32_t error = n == 0 ? 10054 : arc_net_os_error();
        *sent = total;
        if (arc_net_would_block(error)) return 0;
        return -1;
    }
    *sent = total;
    return 1;
}

static int arc_tls_flush_out(ArcTlsSession* s) {
    if (s->out_off >= s->out_len) {
        s->out_off = 0;
        s->out_len = 0;
        return 1;
    }
    int sent = 0;
    int rc = arc_tls_send_raw(s->socket, s->out + s->out_off, s->out_len - s->out_off, &sent);
    s->out_off += sent;
    if (rc == 1) {
        s->out_off = 0;
        s->out_len = 0;
    }
    return rc;
}

static int arc_tls_queue_out(ArcTlsSession* s, const unsigned char* data, int count) {
    unsigned char* next = (unsigned char*)realloc(s->out, (size_t)count);
    if (!next) return 0;
    s->out = next;
    memcpy(s->out, data, (size_t)count);
    s->out_len = count;
    s->out_off = 0;
    return 1;
}

static int arc_tls_recv_raw(int64_t socket, unsigned char* data, int count, int* got) {
#ifdef _WIN32
    int n = recv((SOCKET)socket, (char*)data, count, 0);
#else
    int n = (int)recv((int)socket, data, (size_t)count, 0);
#endif
    if (n > 0) {
        *got = n;
        return 1;
    }
    if (n == 0) {
        *got = 0;
        return 2;
    }
    int32_t error = arc_net_os_error();
    if (arc_net_would_block(error)) {
        *got = 0;
        return 0;
    }
    *got = 0;
    return -1;
}

static int arc_tls_ensure_enc(ArcTlsSession* s, int extra) {
    /* Bound unauthenticated input accumulated during the handshake. */
    if (extra < 0 || extra > 1024 * 1024 - s->enc_len) return 0;
    if (s->enc_len + extra <= s->enc_cap) return 1;
    int cap = s->enc_cap ? s->enc_cap * 2 : 4096;
    while (cap < s->enc_len + extra) cap *= 2;
    unsigned char* next = (unsigned char*)realloc(s->enc, (size_t)cap);
    if (!next) return 0;
    s->enc = next;
    s->enc_cap = cap;
    return 1;
}

static unsigned char* arc_tls_read_file(const char* path, int* length) {
    FILE* file = fopen(path, "rb");
    if (!file) return NULL;
    if (fseek(file, 0, SEEK_END) != 0) {
        fclose(file);
        return NULL;
    }
    long size = ftell(file);
    if (size <= 0 || size > 1024 * 1024) {
        fclose(file);
        return NULL;
    }
    rewind(file);
    unsigned char* data = (unsigned char*)malloc((size_t)size + 1);
    if (!data) {
        fclose(file);
        return NULL;
    }
    size_t n = fread(data, 1, (size_t)size, file);
    fclose(file);
    data[n] = 0;
    *length = (int)n;
    return data;
}

static int arc_tls_b64(unsigned char c) {
    if (c >= 'A' && c <= 'Z') return c - 'A';
    if (c >= 'a' && c <= 'z') return c - 'a' + 26;
    if (c >= '0' && c <= '9') return c - '0' + 52;
    if (c == '+') return 62;
    if (c == '/') return 63;
    return -1;
}

static unsigned char* arc_tls_decode_pem(const unsigned char* text, int length, int* out_len) {
    const char* begin = strstr((const char*)text, "-----BEGIN");
    if (!begin) {
        unsigned char* copy = (unsigned char*)malloc((size_t)length);
        if (!copy) return NULL;
        memcpy(copy, text, (size_t)length);
        *out_len = length;
        return copy;
    }
    const char* body = strchr(begin, '\n');
    if (!body) return NULL;
    body++;
    const char* end = strstr(body, "-----END");
    if (!end) return NULL;
    unsigned char* der = (unsigned char*)malloc((size_t)(end - body));
    if (!der) return NULL;
    uint32_t acc = 0;
    int bits = 0, n = 0;
    for (const char* p = body; p < end; p++) {
        if (*p == '\r' || *p == '\n' || *p == ' ') continue;
        if (*p == '=') break;
        int v = arc_tls_b64((unsigned char)*p);
        if (v < 0) continue;
        acc = (acc << 6) | v;
        bits += 6;
        if (bits >= 8) {
            bits -= 8;
            der[n++] = (unsigned char)((acc >> bits) & 0xFF);
        }
    }
    *out_len = n;
    return der;
}

static wchar_t* arc_tls_widen(const char* host) {
    int n = MultiByteToWideChar(CP_UTF8, 0, host, -1, NULL, 0);
    if (n <= 0) return NULL;
    wchar_t* wide = (wchar_t*)malloc((size_t)n * sizeof(wchar_t));
    if (!wide) return NULL;
    MultiByteToWideChar(CP_UTF8, 0, host, -1, wide, n);
    return wide;
}

static int arc_tls_validate(ArcTlsSession* s) {
    PCCERT_CONTEXT cert = NULL;
    if (QueryContextAttributes(&s->ctx, SECPKG_ATTR_REMOTE_CERT_CONTEXT, &cert) != SEC_E_OK || !cert)
        return 0;
    HCERTSTORE extra = NULL;
    HCERTCHAINENGINE engine = HCCE_CURRENT_USER;
    const char* root_path = getenv("ARCSHARP_TLS_TEST_ROOT");
    if (root_path && root_path[0]) {
        int file_len = 0;
        unsigned char* file = arc_tls_read_file(root_path, &file_len);
        int der_len = 0;
        unsigned char* der = file ? arc_tls_decode_pem(file, file_len, &der_len) : NULL;
        free(file);
        if (der) {
            extra = CertOpenStore(CERT_STORE_PROV_MEMORY, 0, 0, 0, NULL);
        }
        BOOL root_added = extra && CertAddEncodedCertificateToStore(
            extra, X509_ASN_ENCODING, der, der_len, CERT_STORE_ADD_ALWAYS, NULL);
        free(der);
        CERT_CHAIN_ENGINE_CONFIG config;
        memset(&config, 0, sizeof(config));
        config.cbSize = sizeof(config);
        config.hExclusiveRoot = extra;
        if (!root_added || !CertCreateCertificateChainEngine(&config, &engine)) {
            if (extra) CertCloseStore(extra, 0);
            CertFreeCertificateContext(cert);
            return 0;
        }
    }
    CERT_CHAIN_PARA para;
    memset(&para, 0, sizeof(para));
    para.cbSize = sizeof(para);
    PCCERT_CHAIN_CONTEXT chain = NULL;
    BOOL built = CertGetCertificateChain(engine, cert, NULL, cert->hCertStore, &para, 0, NULL, &chain);
    int ok = 0;
    if (built && chain) {
        wchar_t* host = arc_tls_widen(s->host);
        SSL_EXTRA_CERT_CHAIN_POLICY_PARA ssl;
        memset(&ssl, 0, sizeof(ssl));
        ssl.cbSize = sizeof(ssl);
        ssl.dwAuthType = AUTHTYPE_SERVER;
        ssl.pwszServerName = host;
        CERT_CHAIN_POLICY_PARA policy;
        memset(&policy, 0, sizeof(policy));
        policy.cbSize = sizeof(policy);
        policy.pvExtraPolicyPara = &ssl;
        CERT_CHAIN_POLICY_STATUS status;
        memset(&status, 0, sizeof(status));
        status.cbSize = sizeof(status);
        if (host && CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_SSL, chain, &policy, &status) && status.dwError == 0)
            ok = 1;
        free(host);
        CertFreeCertificateChain(chain);
    }
    if (engine != HCCE_CURRENT_USER) CertFreeCertificateChainEngine(engine);
    if (extra) CertCloseStore(extra, 0);
    CertFreeCertificateContext(cert);
    return ok;
}

static int arc_tls_backend_start(ArcTlsSession* s) {
    SCHANNEL_CRED cred;
    memset(&cred, 0, sizeof(cred));
    cred.dwVersion = SCHANNEL_CRED_VERSION;
    cred.grbitEnabledProtocols = SP_PROT_TLS1_2_CLIENT | SP_PROT_TLS1_3_CLIENT;
    cred.dwFlags = SCH_CRED_NO_DEFAULT_CREDS | SCH_CRED_MANUAL_CRED_VALIDATION;
    TimeStamp expiry;
    if (AcquireCredentialsHandleA(NULL, UNISP_NAME_A, SECPKG_CRED_OUTBOUND, NULL, &cred, NULL, NULL, &s->cred, &expiry) != SEC_E_OK)
        return -1;
    s->cred_ok = 1;
    return 0;
}

static int arc_tls_backend_handshake(ArcTlsSession* s) {
    for (;;) {
        int flushed = arc_tls_flush_out(s);
        if (flushed == 0) return 0;
        if (flushed < 0) return -1;
        if (s->hs_complete) {
            if (!arc_tls_validate(s)) return -1;
            if (QueryContextAttributes(&s->ctx, SECPKG_ATTR_STREAM_SIZES, &s->sizes) != SEC_E_OK) return -1;
            s->ready = 1;
            return 1;
        }
        SecBuffer out_buf;
        memset(&out_buf, 0, sizeof(out_buf));
        out_buf.BufferType = SECBUFFER_TOKEN;
        SecBufferDesc out_desc;
        out_desc.ulVersion = SECBUFFER_VERSION;
        out_desc.cBuffers = 1;
        out_desc.pBuffers = &out_buf;
        SecBuffer in_bufs[2];
        SecBufferDesc in_desc;
        DWORD attrs = 0;
        TimeStamp expiry;
        SECURITY_STATUS st;
        DWORD flags = ISC_REQ_SEQUENCE_DETECT | ISC_REQ_REPLAY_DETECT | ISC_REQ_CONFIDENTIALITY
            | ISC_REQ_ALLOCATE_MEMORY | ISC_REQ_STREAM | ISC_REQ_MANUAL_CRED_VALIDATION;
        if (!s->hs_started) {
            st = InitializeSecurityContextA(&s->cred, NULL, s->host, flags, 0, 0, NULL, 0, &s->ctx, &out_desc, &attrs, &expiry);
            s->ctx_ok = 1;
            s->hs_started = 1;
        } else {
            if (s->enc_len == 0) {
                if (!arc_tls_ensure_enc(s, 4096)) return -1;
                int got = 0;
                int rc = arc_tls_recv_raw(s->socket, s->enc + s->enc_len, s->enc_cap - s->enc_len, &got);
                if (rc == 0) return 0;
                if (rc != 1) return -1;
                s->enc_len += got;
            }
            memset(in_bufs, 0, sizeof(in_bufs));
            in_bufs[0].BufferType = SECBUFFER_TOKEN;
            in_bufs[0].pvBuffer = s->enc;
            in_bufs[0].cbBuffer = (unsigned long)s->enc_len;
            in_bufs[1].BufferType = SECBUFFER_EMPTY;
            in_desc.ulVersion = SECBUFFER_VERSION;
            in_desc.cBuffers = 2;
            in_desc.pBuffers = in_bufs;
            st = InitializeSecurityContextA(&s->cred, &s->ctx, s->host, flags, 0, 0, &in_desc, 0, NULL, &out_desc, &attrs, &expiry);
            if (st == SEC_E_INCOMPLETE_MESSAGE) {
                if (!arc_tls_ensure_enc(s, 4096)) return -1;
                int got = 0;
                int rc = arc_tls_recv_raw(s->socket, s->enc + s->enc_len, s->enc_cap - s->enc_len, &got);
                if (rc == 0) return 0;
                if (rc != 1) return -1;
                s->enc_len += got;
                continue;
            }
            if (in_bufs[1].BufferType == SECBUFFER_EXTRA && in_bufs[1].cbBuffer > 0) {
                int extra = (int)in_bufs[1].cbBuffer;
                memmove(s->enc, s->enc + (s->enc_len - extra), (size_t)extra);
                s->enc_len = extra;
            } else if (st == SEC_E_OK || st == SEC_I_CONTINUE_NEEDED) {
                s->enc_len = 0;
            }
        }
        if (out_buf.cbBuffer && out_buf.pvBuffer) {
            if (!arc_tls_queue_out(s, (unsigned char*)out_buf.pvBuffer, (int)out_buf.cbBuffer)) {
                FreeContextBuffer(out_buf.pvBuffer);
                return -1;
            }
            FreeContextBuffer(out_buf.pvBuffer);
            int flush = arc_tls_flush_out(s);
            if (st == SEC_E_OK) s->hs_complete = 1;
            if (flush == 0) return 0;
            if (flush < 0) return -1;
        } else if (st == SEC_E_OK) {
            s->hs_complete = 1;
        }
        if (st == SEC_I_CONTINUE_NEEDED) continue;
        if (st != SEC_E_OK && !s->hs_complete) return -1;
        if (!arc_tls_validate(s)) return -1;
        if (QueryContextAttributes(&s->ctx, SECPKG_ATTR_STREAM_SIZES, &s->sizes) != SEC_E_OK) return -1;
        s->ready = 1;
        return 1;
    }
}

static int arc_tls_backend_write(ArcTlsSession* s, const unsigned char* data, int count, int* wrote) {
    if (s->pending_plain) {
        int flush = arc_tls_flush_out(s);
        if (flush == 0) return 0;
        if (flush < 0) return -1;
        *wrote = s->pending_plain;
        s->pending_plain = 0;
        return 1;
    }
    int max = (int)s->sizes.cbMaximumMessage;
    if (max <= 0) max = 16384;
    if (count > max) count = max;
    int total = (int)s->sizes.cbHeader + count + (int)s->sizes.cbTrailer;
    unsigned char* packet = (unsigned char*)malloc((size_t)total);
    if (!packet) return -1;
    memcpy(packet + s->sizes.cbHeader, data, (size_t)count);
    SecBuffer bufs[4];
    memset(bufs, 0, sizeof(bufs));
    bufs[0].BufferType = SECBUFFER_STREAM_HEADER;
    bufs[0].pvBuffer = packet;
    bufs[0].cbBuffer = s->sizes.cbHeader;
    bufs[1].BufferType = SECBUFFER_DATA;
    bufs[1].pvBuffer = packet + s->sizes.cbHeader;
    bufs[1].cbBuffer = (unsigned long)count;
    bufs[2].BufferType = SECBUFFER_STREAM_TRAILER;
    bufs[2].pvBuffer = packet + s->sizes.cbHeader + count;
    bufs[2].cbBuffer = s->sizes.cbTrailer;
    bufs[3].BufferType = SECBUFFER_EMPTY;
    SecBufferDesc desc;
    desc.ulVersion = SECBUFFER_VERSION;
    desc.cBuffers = 4;
    desc.pBuffers = bufs;
    if (EncryptMessage(&s->ctx, 0, &desc, 0) != SEC_E_OK) {
        free(packet);
        return -1;
    }
    int packet_len = (int)(bufs[0].cbBuffer + bufs[1].cbBuffer + bufs[2].cbBuffer);
    if (!arc_tls_queue_out(s, packet, packet_len)) {
        free(packet);
        return -1;
    }
    free(packet);
    int flush = arc_tls_flush_out(s);
    if (flush == 0) {
        s->pending_plain = count;
        return 0;
    }
    if (flush < 0) return -1;
    *wrote = count;
    return 1;
}

static int arc_tls_backend_read(ArcTlsSession* s, unsigned char* data, int count, int* got) {
    if (s->app_off < s->app_len) {
        int n = s->app_len - s->app_off;
        if (n > count) n = count;
        memcpy(data, s->app + s->app_off, (size_t)n);
        s->app_off += n;
        *got = n;
        return 1;
    }
    for (;;) {
        if (s->enc_len == 0) {
            if (!arc_tls_ensure_enc(s, 4096)) return -1;
            int recvd = 0;
            int rc = arc_tls_recv_raw(s->socket, s->enc, s->enc_cap, &recvd);
            if (rc == 0) return 0;
            if (rc < 0) {
                *got = 0;
                return -1;
            }
            if (rc == 2) {
                *got = 0;
                return 1;
            }
            s->enc_len = recvd;
        }
        SecBuffer bufs[4];
        memset(bufs, 0, sizeof(bufs));
        bufs[0].BufferType = SECBUFFER_DATA;
        bufs[0].pvBuffer = s->enc;
        bufs[0].cbBuffer = (unsigned long)s->enc_len;
        bufs[1].BufferType = SECBUFFER_EMPTY;
        bufs[2].BufferType = SECBUFFER_EMPTY;
        bufs[3].BufferType = SECBUFFER_EMPTY;
        SecBufferDesc desc;
        desc.ulVersion = SECBUFFER_VERSION;
        desc.cBuffers = 4;
        desc.pBuffers = bufs;
        SECURITY_STATUS st = DecryptMessage(&s->ctx, &desc, 0, NULL);
        if (st == SEC_E_INCOMPLETE_MESSAGE) {
            if (!arc_tls_ensure_enc(s, 4096)) return -1;
            int recvd = 0;
            int rc = arc_tls_recv_raw(s->socket, s->enc + s->enc_len, s->enc_cap - s->enc_len, &recvd);
            if (rc == 0) return 0;
            if (rc != 1) return -1;
            s->enc_len += recvd;
            continue;
        }
        if (st == SEC_I_CONTEXT_EXPIRED) {
            *got = 0;
            return 1;
        }
        if (st != SEC_E_OK) return -1;
        unsigned char* plain = NULL;
        int plain_len = 0;
        int extra = 0;
        unsigned char* extra_ptr = NULL;
        for (int i = 0; i < 4; i++) {
            if (bufs[i].BufferType == SECBUFFER_DATA) {
                plain = (unsigned char*)bufs[i].pvBuffer;
                plain_len = (int)bufs[i].cbBuffer;
            } else if (bufs[i].BufferType == SECBUFFER_EXTRA) {
                extra_ptr = (unsigned char*)bufs[i].pvBuffer;
                extra = (int)bufs[i].cbBuffer;
            }
        }
        if (plain && plain_len > 0) {
            unsigned char* next = (unsigned char*)realloc(s->app, (size_t)plain_len);
            if (!next) return -1;
            s->app = next;
            memcpy(s->app, plain, (size_t)plain_len);
            s->app_len = plain_len;
            s->app_off = 0;
        }
        if (extra > 0 && extra_ptr) {
            memmove(s->enc, extra_ptr, (size_t)extra);
            s->enc_len = extra;
        } else {
            s->enc_len = 0;
        }
        if (s->app_off < s->app_len) {
            int n = s->app_len - s->app_off;
            if (n > count) n = count;
            memcpy(data, s->app + s->app_off, (size_t)n);
            s->app_off += n;
            *got = n;
            return 1;
        }
    }
}

static void arc_tls_backend_free(ArcTlsSession* s) {
    if (s->ctx_ok) DeleteSecurityContext(&s->ctx);
    if (s->cred_ok) FreeCredentialsHandle(&s->cred);
    s->ctx_ok = 0;
    s->cred_ok = 0;
}

#else
#include <openssl/ssl.h>
#include <openssl/err.h>
#include <openssl/x509v3.h>

static int arc_tls_backend_start(ArcTlsSession* s) {
    SSL_CTX* ctx = SSL_CTX_new(TLS_client_method());
    if (!ctx) return -1;
    if (SSL_CTX_set_min_proto_version(ctx, TLS1_2_VERSION) != 1) {
        SSL_CTX_free(ctx);
        return -1;
    }
    SSL_CTX_set_verify(ctx, SSL_VERIFY_PEER, NULL);
    SSL_CTX_set_default_verify_paths(ctx);
    const char* root_path = getenv("ARCSHARP_TLS_TEST_ROOT");
    if (root_path && root_path[0] && SSL_CTX_load_verify_locations(ctx, root_path, NULL) != 1) {
        SSL_CTX_free(ctx);
        return -1;
    }
    SSL* ssl = SSL_new(ctx);
    if (!ssl) {
        SSL_CTX_free(ctx);
        return -1;
    }
    unsigned char address[16];
    int ip = inet_pton(AF_INET, s->host, address) == 1 || inet_pton(AF_INET6, s->host, address) == 1;
    int name_ok = ip ? X509_VERIFY_PARAM_set1_ip_asc(SSL_get0_param(ssl), s->host)
        : SSL_set_tlsext_host_name(ssl, s->host) && SSL_set1_host(ssl, s->host);
    if (SSL_set_fd(ssl, (int)s->socket) != 1 || name_ok != 1) {
        SSL_free(ssl);
        SSL_CTX_free(ctx);
        return -1;
    }
    SSL_set_connect_state(ssl);
    s->ssl_ctx = ctx;
    s->ssl = ssl;
    return 0;
}

static int arc_tls_backend_handshake(ArcTlsSession* s) {
    SSL* ssl = (SSL*)s->ssl;
    int rc = SSL_do_handshake(ssl);
    if (rc == 1) {
        if (SSL_get_verify_result(ssl) != X509_V_OK) return -1;
        s->ready = 1;
        return 1;
    }
    int err = SSL_get_error(ssl, rc);
    if (err == SSL_ERROR_WANT_READ || err == SSL_ERROR_WANT_WRITE) return 0;
    return -1;
}

static int arc_tls_backend_write(ArcTlsSession* s, const unsigned char* data, int count, int* wrote) {
    int n = SSL_write((SSL*)s->ssl, data, count);
    if (n > 0) {
        *wrote = n;
        return 1;
    }
    int err = SSL_get_error((SSL*)s->ssl, n);
    if (err == SSL_ERROR_WANT_READ || err == SSL_ERROR_WANT_WRITE) return 0;
    return -1;
}

static int arc_tls_backend_read(ArcTlsSession* s, unsigned char* data, int count, int* got) {
    int n = SSL_read((SSL*)s->ssl, data, count);
    if (n > 0) {
        *got = n;
        return 1;
    }
    int err = SSL_get_error((SSL*)s->ssl, n);
    if (err == SSL_ERROR_WANT_READ || err == SSL_ERROR_WANT_WRITE) return 0;
    if (err == SSL_ERROR_ZERO_RETURN) {
        *got = 0;
        return 1;
    }
    return -1;
}

static void arc_tls_backend_free(ArcTlsSession* s) {
    if (s->ssl) {
        SSL_free((SSL*)s->ssl);
        s->ssl = NULL;
    }
    if (s->ssl_ctx) {
        SSL_CTX_free((SSL_CTX*)s->ssl_ctx);
        s->ssl_ctx = NULL;
    }
}
#endif

static ArcTlsSession* arc_tls_get(int64_t id) {
    if (id <= 0 || id > ARC_TLS_MAX) return NULL;
    ArcTlsSession* s = &tls_sessions[id - 1];
    return s->used ? s : NULL;
}

int64_t arc_tls_create(int64_t socket, void* host_str) {
    char* host = arc_net_to_utf8(host_str);
    if (!host) return 0;
    for (int i = 0; i < ARC_TLS_MAX; i++) {
        if (!tls_sessions[i].used) {
            ArcTlsSession* s = &tls_sessions[i];
            memset(s, 0, sizeof(*s));
            s->used = 1;
            s->socket = socket;
            s->host = host;
            if (arc_tls_backend_start(s) != 0) {
                free(host);
                memset(s, 0, sizeof(*s));
                return 0;
            }
            return i + 1;
        }
    }
    free(host);
    return 0;
}

void arc_tls_destroy(int64_t id) {
    ArcTlsSession* s = arc_tls_get(id);
    if (!s) return;
    /* The scheduler lock excludes native TLS access while retiring requests. */
    ArcNetRequest* r = net_head;
    while (r) {
        ArcNetRequest* next = r->next;
        if (arc_net_is_tls(r->kind) && r->handle == id) arc_net_cancel((int64_t)(intptr_t)r);
        r = next;
    }
    arc_tls_backend_free(s);
    free(s->host);
    free(s->enc);
    free(s->app);
    free(s->out);
    memset(s, 0, sizeof(*s));
}

static void arc_tls_socket_closed(int64_t socket) {
    for (int i = 0; i < ARC_TLS_MAX; i++) {
        if (tls_sessions[i].used && tls_sessions[i].socket == socket) {
            tls_sessions[i].failed = 1;
            tls_sessions[i].socket = -1;
        }
    }
}

static void arc_tls_abort(int64_t id) {
    ArcTlsSession* s = arc_tls_get(id);
    if (s) s->failed = 1;
}

static int64_t arc_tls_socket(int64_t id) {
    ArcTlsSession* s = arc_tls_get(id);
    return s ? s->socket : -1;
}

static int32_t arc_tls_want_write(int64_t id) {
    ArcTlsSession* s = arc_tls_get(id);
    if (!s) return 0;
    if (s->out_off < s->out_len) return 1;
#ifdef _WIN32
    return 0;
#else
    return s->ssl && SSL_want_write((SSL*)s->ssl);
#endif
}

static int32_t arc_tls_try_complete(ArcNetRequest* r) {
    ArcTlsSession* s = arc_tls_get(r->handle);
    if (!s || s->failed || s->socket < 0) {
        r->error = 10022;
        r->result = -1;
        return 1;
    }
    if (r->kind == ARC_NET_TLS_HANDSHAKE) {
        int rc = arc_tls_backend_handshake(s);
        if (rc == 0) return 0;
        if (rc < 0) {
            r->error = 10051;
            r->result = -1;
            s->failed = 1;
            return 1;
        }
        r->error = 0;
        r->result = 0;
        return 1;
    }
    if (r->kind == ARC_NET_TLS_SEND) {
        int wrote = 0;
        int rc = arc_tls_backend_write(s, r->bytes + r->offset, r->count - r->offset, &wrote);
        if (rc == 0) return 0;
        if (rc < 0) {
            r->error = 10054;
            r->result = -1;
            return 1;
        }
        r->offset += wrote;
        if (r->offset >= r->count) {
            r->result = r->count;
            r->error = 0;
            return 1;
        }
        return 0;
    }
    if (r->kind == ARC_NET_TLS_RECV) {
        int got = 0;
        int rc = arc_tls_backend_read(s, r->bytes, r->count, &got);
        if (rc == 0) return 0;
        if (rc < 0) {
            r->error = 10054;
            r->result = -1;
            return 1;
        }
        r->result = got;
        r->error = 0;
        return 1;
    }
    r->error = 10022;
    r->result = -1;
    return 1;
}
