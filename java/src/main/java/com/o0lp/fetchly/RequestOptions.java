package com.o0lp.fetchly;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.UncheckedIOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.time.Duration;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;

/** What a request can have. All of it is optional. */
public final class RequestOptions {
    private record Upload(String field, String name, byte[] content, String type) {}

    record Body(byte[] content, String type, List<String> parts) {}

    final Map<String, String> path = new LinkedHashMap<>();
    final List<Header> query = new ArrayList<>();
    final List<Header> headers = new ArrayList<>();
    Duration timeout;

    private final JsonCodec codec;
    private final List<Header> form = new ArrayList<>();
    private final List<Upload> files = new ArrayList<>();
    private Body body;

    RequestOptions(JsonCodec codec) {
        this.codec = codec;
    }

    /**
     * Fills in a {@code {name}} of the route. The value is escaped.
     *
     * @param name the name between the braces
     * @param value the value, which can't be empty
     * @return these options
     */
    public RequestOptions path(String name, Object value) {
        path.put(name, text(value));
        return this;
    }

    /**
     * Adds a query parameter. The value is escaped.
     *
     * @param name the name
     * @param value the value. A list repeats the name, and null sends an empty value.
     * @return these options
     */
    public RequestOptions query(String name, Object value) {
        add(query, name, value);
        return this;
    }

    /**
     * Adds a header, in the place of the same one of the client.
     *
     * @param name such as {@code Accept}
     * @param value the value
     * @return these options
     */
    public RequestOptions header(String name, String value) {
        headers.add(new Header(name, value));
        return this;
    }

    /**
     * Sends a value as JSON, for example an object of your own, a record, a {@code Map} or a {@code List}.
     *
     * @param value the value. Null is no body.
     * @return these options
     */
    public RequestOptions json(Object value) {
        return value == null ? this : body(codec == null ? Codecs.Found.CODEC.write(value) : codec.write(value));
    }

    /**
     * Sends a finished text. It is sent as JSON, unless a Content-Type header says otherwise.
     *
     * @param text the text
     * @return these options
     */
    public RequestOptions body(String text) {
        return setBody(text.getBytes(StandardCharsets.UTF_8), "application/json; charset=utf-8");
    }

    /**
     * Sends bytes. They are sent as {@code application/octet-stream}, unless a Content-Type header says otherwise.
     *
     * @param content the bytes
     * @return these options
     */
    public RequestOptions body(byte[] content) {
        return setBody(content.clone(), "application/octet-stream");
    }

    /**
     * Adds a field of a form. It can be sent together with files.
     *
     * @param name the name
     * @param value the value. A list repeats the name, and null sends an empty value.
     * @return these options
     */
    public RequestOptions form(String name, Object value) {
        add(form, name, value);
        return this;
    }

    /**
     * Uploads a file. Its type follows from its name.
     *
     * @param field the name of the field
     * @param file the file
     * @return these options
     */
    public RequestOptions file(String field, Path file) {
        try {
            var type = Files.probeContentType(file);
            return file(field, String.valueOf(file.getFileName()), Files.readAllBytes(file), type);
        } catch (IOException error) {
            throw new UncheckedIOException(error);
        }
    }

    /**
     * Uploads a file that isn't on the disk.
     *
     * @param field the name of the field
     * @param name the name of the file
     * @param content what is in it
     * @param type such as {@code text/plain}, or null if it isn't known
     * @return these options
     */
    public RequestOptions file(String field, String name, byte[] content, String type) {
        files.add(new Upload(field, name, content.clone(), type == null ? "application/octet-stream" : type));
        return this;
    }

    /**
     * Sets the time for this request, with redirects and the body.
     *
     * @param timeout the time, or {@link Client#NO_LIMIT}
     * @return these options
     */
    public RequestOptions timeout(Duration timeout) {
        this.timeout = ClientOptions.checkTimeout(timeout);
        return this;
    }

    private RequestOptions setBody(byte[] content, String type) {
        if (body != null) throw new IllegalArgumentException("A request has one body, and not two.");
        body = new Body(content, type, List.of());
        return this;
    }

    private static void add(List<Header> target, String name, Object value) {
        if (value instanceof Iterable<?> values) for (var item : values) target.add(new Header(name, text(item)));
        else target.add(new Header(name, text(value)));
    }

    private static String text(Object value) {
        return value == null ? "" : value.toString();
    }

    boolean isUpload() {
        return !files.isEmpty();
    }

    Body toBody() {
        if (body != null && (isUpload() || !form.isEmpty()))
            throw new IllegalArgumentException(
                    "A request has one body, and not a form or a file together with another.");
        if (isUpload()) return toUpload();
        if (form.isEmpty()) return body == null ? new Body(null, null, List.of()) : body;
        var text = Address.pairs(form).replace("%20", "+");
        return new Body(text.getBytes(StandardCharsets.UTF_8), "application/x-www-form-urlencoded", List.of());
    }

    private Body toUpload() {
        var boundary = "fetchly-" + UUID.randomUUID().toString().replace("-", "");
        var content = new ByteArrayOutputStream();
        var parts = new ArrayList<String>();
        for (var item : form) {
            writeText(content, start(boundary, item.name()) + "\r\n\r\n" + item.value() + "\r\n");
            var value = Masking.isSensitiveField(item.name()) ? Masking.MASK : item.value();
            parts.add(item.name() + "=" + value);
        }
        for (var file : files) {
            var name = "; filename=" + quote(file.name);
            writeText(content, start(boundary, file.field) + name + "\r\nContent-Type: " + file.type + "\r\n\r\n");
            content.writeBytes(file.content);
            writeText(content, "\r\n");
            parts.add("%s=@%s;type=%s".formatted(file.field, file.name, file.type));
        }
        writeText(content, "--" + boundary + "--\r\n");
        return new Body(content.toByteArray(), "multipart/form-data; boundary=" + boundary, List.copyOf(parts));
    }

    private static void writeText(ByteArrayOutputStream content, String text) {
        content.writeBytes(text.getBytes(StandardCharsets.UTF_8));
    }

    private static String start(String boundary, String name) {
        return "--" + boundary + "\r\nContent-Disposition: form-data; name=" + quote(name);
    }

    /** Quotes as the WHATWG rules for form data say, which browsers use. */
    private static String quote(String value) {
        return '"' + value.replace("\r", "%0D").replace("\n", "%0A").replace("\"", "%22") + '"';
    }
}
