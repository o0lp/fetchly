package com.o0lp.fetchly;

import java.time.Duration;
import java.util.List;

/** What is sent: the finished address, the headers and the body. A {@link Transport} gets one of these. */
public final class Request {
    private final String method;
    private final String url;
    private final List<Header> headers;
    private final byte[] body;
    private final Duration timeout;

    Request(String method, String url, List<Header> headers, byte[] body, Duration timeout) {
        this.method = method;
        this.url = url;
        this.headers = List.copyOf(headers);
        this.body = body;
        this.timeout = timeout;
    }

    /**
     * The method in upper case.
     *
     * @return such as {@code POST}
     */
    public String method() {
        return method;
    }

    /**
     * The absolute address, with nothing masked.
     *
     * @return the address
     */
    public String url() {
        return url;
    }

    /**
     * The headers, with nothing masked.
     *
     * @return the headers in the order in which they are sent
     */
    public List<Header> headers() {
        return headers;
    }

    /**
     * The body.
     *
     * @return the bytes, or null for a request without a body
     */
    public byte[] body() {
        return body == null ? null : body.clone();
    }

    /**
     * The time that the transport has for the whole request.
     *
     * @return the time, or {@link Client#NO_LIMIT}
     */
    public Duration timeout() {
        return timeout;
    }

    /** Writes the method and the address, with sensitive values masked. */
    @Override
    public String toString() {
        return method + " " + Masking.maskAddress(url);
    }
}
