package com.o0lp.fetchly;

/** No complete response arrived in time. */
public final class RequestTimeoutException extends RequestException {
    private static final long serialVersionUID = 1;

    RequestTimeoutException(String message, Throwable cause) {
        super(message, cause);
    }
}
