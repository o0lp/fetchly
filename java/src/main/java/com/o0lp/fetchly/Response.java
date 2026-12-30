package com.o0lp.fetchly;

import java.lang.reflect.Type;
import java.net.http.HttpHeaders;
import java.time.Duration;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.TreeMap;

/** What came back. A 404 or 500 is an ordinary response, because a test may want to check it. */
public final class Response {
    private final Reply reply;
    private final String url;
    private final HttpHeaders headers;
    private final String text;
    private final String sentBody;
    private final Exchange exchange;
    private final JsonCodec codec;

    Response(Request request, List<String> parts, Duration elapsed, Reply reply, JsonCodec codec) {
        this.reply = reply;
        this.url = reply.url == null ? request.url() : reply.url;
        Map<String, List<String>> values = new TreeMap<>(String.CASE_INSENSITIVE_ORDER);
        for (var header : reply.headers)
            values.computeIfAbsent(header.name(), name -> new ArrayList<>()).add(header.value());
        this.headers = HttpHeaders.of(values, (name, value) -> true);
        this.text = Exchange.decode(reply.body, contentType());
        var body = request.body();
        this.sentBody = body == null || !parts.isEmpty() ? null : Exchange.decode(body, "");
        this.exchange = new Exchange(request, parts, elapsed, reply, null);
        this.codec = codec;
    }

    /**
     * The status.
     *
     * @return such as 201
     */
    public int status() {
        return reply.status;
    }

    /**
     * The usual text for the status. Java doesn't give the one that the server sent.
     *
     * @return such as {@code Not Found}, or an empty text
     */
    public String reason() {
        return Texts.reason(reply.status);
    }

    /**
     * Whether the status is 2xx.
     *
     * @return true for 200 to 299
     */
    public boolean isSuccess() {
        return reply.status >= 200 && reply.status < 300;
    }

    /**
     * The first value of a header.
     *
     * @param name the name, in upper or lower case
     * @return the value, or null when the response doesn't have it
     */
    public String header(String name) {
        return headers.firstValue(name).orElse(null);
    }

    /**
     * All headers. {@code allValues("Set-Cookie")} lists cookies one by one.
     *
     * @return the headers
     */
    public HttpHeaders headers() {
        return headers;
    }

    /**
     * The body as text.
     *
     * @return the text, in the charset that the server names, or UTF-8
     */
    public String text() {
        return text;
    }

    /**
     * The body as it came.
     *
     * @return the bytes
     */
    public byte[] body() {
        return reply.body.clone();
    }

    /**
     * The address of the response, after redirects.
     *
     * @return the address, with nothing masked
     */
    public String url() {
        return url;
    }

    /**
     * The time until the whole response was there.
     *
     * @return the time
     */
    public Duration elapsed() {
        return exchange.elapsed();
    }

    /**
     * The body of the request.
     *
     * @return the text with nothing masked, or null for an upload or a request without a body
     */
    public String sentBody() {
        return sentBody;
    }

    /**
     * The request and this response as text, with sensitive values masked by name.
     *
     * @return the exchange
     */
    public Exchange exchange() {
        return exchange;
    }

    /**
     * Reads the body as JSON, whatever the status is.
     *
     * @param <T> the type of the value
     * @param type such as {@code Todo.class} or {@code Map.class}
     * @return the value
     */
    public <T> T json(Class<T> type) {
        return type.cast(read(type));
    }

    /**
     * Reads the body as JSON, whatever the status is, for a type such as {@code List<Todo>}.
     *
     * @param <T> the type of the value, which isn't checked
     * @param type from {@code new TypeReference<List<Todo>>() {}.getType()} in Jackson, or {@code TypeToken} in Gson
     * @return the value
     */
    @SuppressWarnings("unchecked")
    public <T> T json(Type type) {
        return (T) read(type);
    }

    /**
     * Reads the body as JSON when it holds the result.
     *
     * <p>That is with a 2xx or 409 status, and not for a page, plain text or a PDF. So a test can check the status
     * first, without an error from an answer that isn't JSON.
     *
     * @param <T> the type of the value
     * @param type such as {@code Todo.class} or {@code Map.class}
     * @return the value, or nothing for all other responses
     */
    public <T> Optional<T> data(Class<T> type) {
        var isOther = List.of("text/html", "text/plain", "application/pdf").contains(Exchange.mediaType(contentType()));
        var hasData = (isSuccess() || reply.status == 409) && !isOther && !text.isBlank();
        return hasData ? Optional.ofNullable(json(type)) : Optional.empty();
    }

    /**
     * Writes a bug report in Markdown that can be pasted into a work item without editing. It expects a successful
     * status.
     *
     * @return the report
     */
    public String toBugReport() {
        return exchange.toBugReport();
    }

    /**
     * Writes a bug report in Markdown that can be pasted into a work item without editing.
     *
     * @param expected what should have happened, such as {@code 201 Created}
     * @return the report
     */
    public String toBugReport(String expected) {
        return exchange.toBugReport(expected);
    }

    /**
     * Writes a curl command that sends the same request. Replace the masked values before you run it.
     *
     * @return the command
     */
    public String toCurl() {
        return exchange.toCurl();
    }

    /**
     * Throws an exception with a bug report when the status isn't 2xx. Use it for setup calls.
     *
     * @return this response
     * @throws StatusException when the status isn't 2xx
     */
    public Response ensureSuccess() {
        if (isSuccess()) return this;
        var summary = "%s %s returned %s in %d ms"
                .formatted(
                        exchange.method(),
                        exchange.address(),
                        exchange.outcome(),
                        Texts.milliseconds(exchange.elapsed()));
        throw new StatusException(summary + "\n\n" + toBugReport(), this);
    }

    /** Writes the request and the status on one line, with sensitive values masked. */
    @Override
    public String toString() {
        return "%s %s: %s".formatted(exchange.method(), exchange.address(), exchange.outcome());
    }

    private Object read(Type type) {
        return (codec == null ? Codecs.Found.CODEC : codec).read(text, type);
    }

    private String contentType() {
        return headers.firstValue("Content-Type").orElse("");
    }
}
