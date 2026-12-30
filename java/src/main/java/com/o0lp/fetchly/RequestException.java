package com.o0lp.fetchly;

/** No response arrived. The cause is the error of the network. */
public class RequestException extends RuntimeException {
    private static final long serialVersionUID = 1;

    RequestException(String message, Throwable cause) {
        super(message, cause);
    }
}
