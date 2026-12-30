package com.o0lp.fetchly;

/** The status was not 2xx. The message has a bug report, in which sensitive values are masked by name. */
public final class StatusException extends RuntimeException {
    private static final long serialVersionUID = 1;

    private final transient Response response;

    StatusException(String message, Response response) {
        super(message);
        this.response = response;
    }

    /**
     * What came back.
     *
     * @return the response
     */
    public Response response() {
        return response;
    }
}
