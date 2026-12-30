package com.o0lp.fetchly;

import java.nio.charset.Charset;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.time.Instant;
import java.time.ZoneOffset;
import java.time.format.DateTimeFormatter;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.OptionalInt;
import java.util.regex.Pattern;

/**
 * One request and its response, or the reason why there is none.
 *
 * <p>Sensitive values are masked when it is created, so it never holds them. They are found by name: headers, query
 * values, JSON properties and form fields. URL paths and other text are not masked.
 */
public final class Exchange {
    private static final int MAX_BODY_LENGTH = 4096;
    private static final Pattern TEXT_TYPE =
            Pattern.compile("(?i)^text/|json|xml|javascript|x-www-form-urlencoded|graphql|yaml");
    private static final Pattern CHARSET = Pattern.compile("(?i);\\s*charset\\s*=\\s*\"?([^\\s;\"]+)");
    private static final DateTimeFormatter TIME =
            DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss", Locale.ROOT).withZone(ZoneOffset.UTC);

    private record Described(List<Header> headers, String body, boolean isCut) {}

    private final String method;
    private final String address;
    private final OptionalInt status;
    private final String outcome;
    private final Duration elapsed;
    private final Instant sentAt;
    private final List<String> parts;
    private final Described sent;
    private final Described received;

    /** The parts are the fields and files of an upload, as curl writes them. */
    Exchange(Request request, List<String> parts, Duration elapsed, Reply reply, Throwable error) {
        this.method = request.method();
        this.address = Masking.maskAddress(request.url());
        this.elapsed = elapsed;
        this.sentAt = Instant.now().minus(elapsed);
        this.parts = parts;
        this.sent = describe(request.headers(), parts.isEmpty() ? request.body() : null);
        this.status = reply == null ? OptionalInt.empty() : OptionalInt.of(reply.status);
        this.outcome = reply == null
                ? "no response (%s)".formatted(Texts.describeError(error))
                : (reply.status + " " + Texts.reason(reply.status)).strip();
        this.received = reply == null ? null : describe(reply.headers, reply.body);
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
     * The address that was requested, before any redirect.
     *
     * @return the address, with sensitive values masked
     */
    public String address() {
        return address;
    }

    /**
     * The status of the response.
     *
     * @return the status, or nothing when no response arrived
     */
    public OptionalInt status() {
        return status;
    }

    /**
     * What happened.
     *
     * @return for example {@code 500 Internal Server Error}
     */
    public String outcome() {
        return outcome;
    }

    /**
     * The time until the whole response was there, or until the request failed.
     *
     * @return the time
     */
    public Duration elapsed() {
        return elapsed;
    }

    /**
     * Writes a curl command that sends the same request. Replace the masked values before you run it.
     *
     * @return the command
     */
    public String toCurl() {
        var isUpload = !parts.isEmpty();
        var command = "curl";
        // curl chooses GET by itself, and POST for a body.
        if (!method.equals(sent.body != null || isUpload ? "POST" : "GET"))
            command += method.equals("HEAD") ? " --head" : " -X " + method;
        var lines = new ArrayList<String>();
        lines.add(command + " " + quote(address));
        for (var header : sent.headers) {
            // curl writes these itself, and a boundary of its own for a form.
            var isWritten = header.name().equalsIgnoreCase("Content-Length")
                    || isUpload && header.name().equalsIgnoreCase("Content-Type");
            if (!isWritten) lines.add("-H " + quote(header.name() + ": " + header.value()));
        }
        for (var part : parts) lines.add("-F " + quote(part));
        if (sent.body != null) lines.add("--data-raw " + quote(sent.body));
        return String.join(" \\\n  ", lines) + (sent.isCut ? "\n# The body is longer than this and was cut." : "");
    }

    /**
     * Writes a bug report in Markdown that can be pasted into a work item without editing. It expects a successful
     * status.
     *
     * @return the report
     */
    public String toBugReport() {
        return toBugReport("A successful status (2xx).");
    }

    /**
     * Writes a bug report in Markdown that can be pasted into a work item without editing.
     *
     * @param expected what should have happened, such as {@code 201 Created}
     * @return the report
     */
    public String toBugReport(String expected) {
        var line = outcome.replaceAll("[\r\n]+", " ");
        return String.join(
                "\n\n",
                "# %s %s: %s".formatted(method, address, line),
                "## Steps to reproduce",
                "Send this request:",
                block("shell", toCurl()),
                "## Expected result",
                expected,
                "## Actual result",
                line,
                block("text", toString()),
                "- **Sent:** %s UTC".formatted(TIME.format(sentAt)));
    }

    /** Writes the request and the response. Each body is limited to 4096 characters. */
    @Override
    public String toString() {
        var lines = new ArrayList<String>();
        lines.add("> " + method + " " + address);
        write(lines, "> ", sent);
        for (var part : parts) lines.add("> " + part);
        lines.add("");
        lines.add("< %s, after %d ms".formatted(outcome, Texts.milliseconds(elapsed)));
        if (received != null) write(lines, "< ", received);
        return String.join("\n", lines);
    }

    /** Reads a body as text. UTF-8 when the server names no charset, or one that does not exist. */
    static String decode(byte[] body, String contentType) {
        var charset = StandardCharsets.UTF_8;
        var found = CHARSET.matcher(contentType);
        if (found.find()) charset = charset(found.group(1));
        var text = new String(body, charset);
        return text.startsWith("\ufeff") ? text.substring(1) : text;
    }

    private static Charset charset(String name) {
        try {
            return Charset.forName(name);
        } catch (IllegalArgumentException error) {
            return StandardCharsets.UTF_8;
        }
    }

    static String mediaType(String contentType) {
        return contentType.replaceFirst("(?s);.*", "").strip().toLowerCase(Locale.ROOT);
    }

    private static Described describe(List<Header> headers, byte[] body) {
        var masked = headers.stream()
                .map(it -> new Header(it.name(), Masking.maskHeader(it.name(), it.value())))
                .toList();
        if (body == null || body.length == 0) return new Described(masked, null, false);
        var contentType = headers.stream()
                .filter(it -> it.name().equalsIgnoreCase("Content-Type"))
                .map(Header::value)
                .findFirst()
                .orElse("");
        var type = mediaType(contentType);
        if (!type.isEmpty() && !TEXT_TYPE.matcher(type).find())
            return new Described(masked, "(%d bytes of %s)".formatted(body.length, type), false);
        var text = decode(body, contentType);
        if (text.length() <= MAX_BODY_LENGTH) return new Described(masked, Masking.maskBody(text), false);
        // Never half of a character that Java keeps in two.
        var end = MAX_BODY_LENGTH - (Character.isHighSurrogate(text.charAt(MAX_BODY_LENGTH - 1)) ? 1 : 0);
        var start = Masking.maskBody(text.substring(0, end));
        return new Described(masked, "%s... (%d characters in total)".formatted(start, text.length()), true);
    }

    private static void write(List<String> lines, String mark, Described message) {
        for (var header : message.headers) lines.add(mark + header.name() + ": " + header.value());
        if (message.body == null) return;
        lines.add("");
        lines.add(message.body);
    }

    private static String quote(String value) {
        return "'" + value.replace("'", "'\\''") + "'";
    }

    private static String block(String language, String content) {
        // A fence has to be longer than any row of backticks in its content.
        var fence = "```";
        while (content.contains(fence)) fence += "`";
        return fence + language + "\n" + content + "\n" + fence;
    }
}
