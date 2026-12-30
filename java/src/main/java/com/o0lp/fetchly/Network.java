package com.o0lp.fetchly;

import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.io.InterruptedIOException;
import java.net.ProxySelector;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpRequest.BodyPublishers;
import java.net.http.HttpResponse;
import java.net.http.HttpResponse.BodyHandlers;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.zip.GZIPInputStream;
import java.util.zip.InflaterInputStream;
import javax.net.ssl.SSLContext;

/** Sends requests with the HTTP client of Java, over HTTP/1.1 and without cookies. */
final class Network implements Transport {
    private static final int MAX_REDIRECTS = 50;
    private static final Set<Integer> REDIRECTS = Set.of(300, 301, 302, 303, 307, 308);

    /** Time ran out. */
    static final class TimeIsUp extends InterruptedIOException {
        private static final long serialVersionUID = 1;

        TimeIsUp() {
            super("timed out");
            initCause(new TimeoutException("timed out"));
        }
    }

    private final HttpClient client;
    private final boolean followRedirects;

    Network(boolean followRedirects, SSLContext tls, ProxySelector proxy) {
        // Fetchly follows redirects itself, because Java would send secret headers along.
        var builder =
                HttpClient.newBuilder().version(HttpClient.Version.HTTP_1_1).followRedirects(HttpClient.Redirect.NEVER);
        if (tls != null) builder.sslContext(tls);
        if (proxy != null) builder.proxy(proxy);
        this.client = builder.build();
        this.followRedirects = followRedirects;
    }

    @Override
    public Reply send(Request request) throws IOException, InterruptedException {
        var start = System.nanoTime();
        for (var count = 1; ; count++) {
            var response = sendOnce(request, request.timeout().minusNanos(System.nanoTime() - start));
            var next = followRedirects && count < MAX_REDIRECTS ? follow(request, response) : null;
            if (next == null) return read(response, request.url());
            request = next;
        }
    }

    private HttpResponse<byte[]> sendOnce(Request request, Duration left) throws IOException, InterruptedException {
        var builder = HttpRequest.newBuilder(URI.create(Address.withoutUser(request.url())));
        var body = request.body();
        if (body == null && request.method().equals("GET")) builder.GET();
        else
            builder.method(request.method(), body == null ? BodyPublishers.noBody() : BodyPublishers.ofByteArray(body));
        for (var header : request.headers()) builder.header(header.name(), header.value());
        // The timeout of Java's own client ends at the headers, so a slow body would never stop.
        var call = client.sendAsync(builder.build(), BodyHandlers.ofByteArray());
        try {
            // A wait of 292 years is as good as none.
            return call.get(TimeUnit.NANOSECONDS.convert(left), TimeUnit.NANOSECONDS);
        } catch (TimeoutException error) {
            throw new TimeIsUp();
        } catch (ExecutionException error) {
            if (error.getCause() instanceof IOException cause) throw cause;
            throw new IOException(error.getCause());
        } finally {
            call.cancel(true);
        }
    }

    private static Reply read(HttpResponse<byte[]> response, String url) throws IOException {
        var headers = new ArrayList<Header>();
        response.headers().map().forEach((name, values) -> {
            for (var value : values) headers.add(new Header(name, value));
        });
        var encoding = response.headers().firstValue("Content-Encoding").orElse("");
        return new Reply(response.statusCode(), unpack(response.body(), encoding), headers, url);
    }

    /** Fetchly doesn't ask for a packed body, but a test can, and some servers never listen. */
    private static byte[] unpack(byte[] body, String encoding) throws IOException {
        if (body.length == 0) return body;
        var stream = new ByteArrayInputStream(body);
        return switch (encoding.trim().toLowerCase(Locale.ROOT)) {
            case "gzip", "x-gzip" -> new GZIPInputStream(stream).readAllBytes();
            case "deflate" -> new InflaterInputStream(stream).readAllBytes();
            default -> body;
        };
    }

    private static Request follow(Request request, HttpResponse<byte[]> response) throws IOException {
        var status = response.statusCode();
        var location = response.headers().firstValue("Location").orElse("");
        if (!REDIRECTS.contains(status) || location.isEmpty()) return null;
        String after;
        try {
            // A server can send a letter such as é, which Java reads byte by byte.
            var address = new String(location.getBytes(StandardCharsets.ISO_8859_1), StandardCharsets.UTF_8);
            after = Address.resolve(request.url(), address).orElse(null);
        } catch (IllegalArgumentException error) {
            throw new IOException("The server redirects to an address that is not valid");
        }
        // As in .NET: never from a safe connection to one that others can read.
        if (after == null || request.url().startsWith("https:") && !after.startsWith("https:")) return null;
        var becomesGet = request.method().equals("POST") && status <= 302
                || !request.method().equals("HEAD") && status == 303;
        var isSameSite = Address.isSameSite(request.url(), after);
        var headers = new ArrayList<Header>();
        for (var header : request.headers()) {
            var name = header.name().toLowerCase(Locale.ROOT);
            if (List.of("authorization", "host").contains(name)
                    || !isSameSite && Masking.isSensitive(name)
                    || becomesGet && name.startsWith("content-")) continue;
            headers.add(header);
        }
        return new Request(
                becomesGet ? "GET" : request.method(),
                after,
                headers,
                becomesGet ? null : request.body(),
                request.timeout());
    }
}
