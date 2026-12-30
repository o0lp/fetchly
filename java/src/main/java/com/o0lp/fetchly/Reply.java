package com.o0lp.fetchly;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;

/** What came back. A {@link Transport} in a unit test returns one of these, such as {@code Reply.of(200, "{}")}. */
public final class Reply {
    final int status;
    final byte[] body;
    final List<Header> headers;
    final String url;

    Reply(int status, byte[] body, List<Header> headers, String url) {
        this.status = status;
        this.body = body;
        this.headers = List.copyOf(headers);
        this.url = url;
    }

    /**
     * A response without a body.
     *
     * @param status such as 204
     * @return the reply
     */
    public static Reply of(int status) {
        return of(status, new byte[0]);
    }

    /**
     * A response with a text. It has no Content-Type, unless you add it with {@link #header}.
     *
     * @param status such as 200
     * @param body the text, which is sent as UTF-8
     * @return the reply
     */
    public static Reply of(int status, String body) {
        return of(status, body.getBytes(StandardCharsets.UTF_8));
    }

    /**
     * A response with bytes.
     *
     * @param status such as 200
     * @param body the bytes
     * @return the reply
     */
    public static Reply of(int status, byte[] body) {
        return new Reply(status, body.clone(), List.of(), null);
    }

    /**
     * Adds a header. The same name can be there more than once.
     *
     * @param name such as {@code Content-Type}
     * @param value the value
     * @return a new reply with the header
     */
    public Reply header(String name, String value) {
        var more = new ArrayList<>(headers);
        more.add(new Header(name, value));
        return new Reply(status, body, more, url);
    }
}
