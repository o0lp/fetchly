package com.o0lp.fetchly;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.ArrayList;
import java.util.Base64;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.function.Consumer;
import java.util.regex.Pattern;

/**
 * Sends requests to one service.
 *
 * <p>The base URL keeps its path: {@code https://shop.test/api} and {@code /orders} become
 * {@code https://shop.test/api/orders}. A client never changes, and tests that run at the same time can share it.
 *
 * <pre>{@code
 * var api = new Client("https://practice-automation.o0lp.com/api");
 * var response = api.post("todos", it -> it.json(Map.of("title", "Buy milk")));
 * }</pre>
 */
public final class Client {
    /** A timeout for a request that may take forever. */
    public static final Duration NO_LIMIT = Duration.ofSeconds(Long.MAX_VALUE);

    private static final Pattern METHOD_OR_HEADER = Pattern.compile("[!#$%&'*+.^_`|~0-9A-Za-z-]+");
    // Java's client would replace every other letter by a question mark.
    private static final Pattern HEADER_VALUE = Pattern.compile("[\\t\\x20-\\x7e]*");

    private final String baseUrl;
    private final ClientOptions options;
    private final Transport transport;

    /** Makes a client without a base URL, so every route has to be a full address. */
    public Client() {
        this(null);
    }

    /**
     * Makes a client for one service.
     *
     * @param baseUrl the address that every route is added to
     */
    public Client(String baseUrl) {
        this(baseUrl, it -> {});
    }

    /**
     * Makes a client for one service, with settings.
     *
     * @param baseUrl the address that every route is added to
     * @param options sets what is different from the default, such as {@code it -> it.header("Accept", "text/csv")}
     */
    public Client(String baseUrl, Consumer<ClientOptions> options) {
        this.baseUrl = baseUrl;
        this.options = new ClientOptions();
        options.accept(this.options);
        this.transport = this.options.transport != null
                ? this.options.transport
                : new Network(this.options.followRedirects, this.options.tls, this.options.proxy);
    }

    /**
     * Sends a request and returns the response, also when its status is an error.
     *
     * @param method any method, such as {@code OPTIONS}
     * @param route the part after the base URL, or a full address
     * @param options sets what the request has, such as {@code it -> it.query("page", 2)}
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response request(String method, String route, Consumer<RequestOptions> options) {
        var given = new RequestOptions(this.options.json);
        options.accept(given);
        var body = given.toBody();
        var request = build(method, route, given, body);

        var start = System.nanoTime();
        try {
            var reply = transport.send(request);
            var elapsed = Duration.ofNanos(System.nanoTime() - start);
            var response = new Response(request, body.parts(), elapsed, reply, this.options.json);
            ExchangeRecorder.record(response.exchange());
            return response;
        } catch (IOException | InterruptedException error) {
            var elapsed = Duration.ofNanos(System.nanoTime() - start);
            var isInterrupted = error instanceof InterruptedException;
            if (isInterrupted) Thread.currentThread().interrupt();
            var cause = error instanceof Network.TimeIsUp ? error.getCause() : error;
            ExchangeRecorder.record(new Exchange(request, body.parts(), elapsed, null, cause));
            var call = request + " got no response";
            if (error instanceof Network.TimeIsUp)
                throw new RequestTimeoutException(
                        "%s within %s seconds.".formatted(call, Texts.seconds(request.timeout())), error);
            var reason = isInterrupted ? "the thread was interrupted" : Texts.describeError(error);
            throw new RequestException("%s (%s).".formatted(call, reason), error);
        }
    }

    /**
     * Sends a GET request.
     *
     * @param route the part after the base URL, or a full address
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response get(String route) {
        return get(route, it -> {});
    }

    /**
     * Sends a GET request.
     *
     * @param route the part after the base URL, or a full address
     * @param options sets what the request has
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response get(String route, Consumer<RequestOptions> options) {
        return request("GET", route, options);
    }

    /**
     * Sends a POST request.
     *
     * @param route the part after the base URL, or a full address
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response post(String route) {
        return post(route, it -> {});
    }

    /**
     * Sends a POST request.
     *
     * @param route the part after the base URL, or a full address
     * @param options sets what the request has
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response post(String route, Consumer<RequestOptions> options) {
        return request("POST", route, options);
    }

    /**
     * Sends a PUT request.
     *
     * @param route the part after the base URL, or a full address
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response put(String route) {
        return put(route, it -> {});
    }

    /**
     * Sends a PUT request.
     *
     * @param route the part after the base URL, or a full address
     * @param options sets what the request has
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response put(String route, Consumer<RequestOptions> options) {
        return request("PUT", route, options);
    }

    /**
     * Sends a PATCH request.
     *
     * @param route the part after the base URL, or a full address
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response patch(String route) {
        return patch(route, it -> {});
    }

    /**
     * Sends a PATCH request.
     *
     * @param route the part after the base URL, or a full address
     * @param options sets what the request has
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response patch(String route, Consumer<RequestOptions> options) {
        return request("PATCH", route, options);
    }

    /**
     * Sends a DELETE request.
     *
     * @param route the part after the base URL, or a full address
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response delete(String route) {
        return delete(route, it -> {});
    }

    /**
     * Sends a DELETE request.
     *
     * @param route the part after the base URL, or a full address
     * @param options sets what the request has
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response delete(String route, Consumer<RequestOptions> options) {
        return request("DELETE", route, options);
    }

    /**
     * Sends a HEAD request.
     *
     * @param route the part after the base URL, or a full address
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response head(String route) {
        return head(route, it -> {});
    }

    /**
     * Sends a HEAD request.
     *
     * @param route the part after the base URL, or a full address
     * @param options sets what the request has
     * @return the response
     * @throws RequestException when no response arrives
     */
    public Response head(String route, Consumer<RequestOptions> options) {
        return request("HEAD", route, options);
    }

    /**
     * Writes the value of an Authorization header for a user name and a password.
     *
     * @param user the name, without a colon
     * @param password the password
     * @return the value, which is a secret
     */
    public static String basicAuth(String user, String password) {
        if (user.contains(":")) throw new IllegalArgumentException("A user name cannot contain a colon.");
        var text = (user + ":" + password).getBytes(StandardCharsets.UTF_8);
        return "Basic " + Base64.getEncoder().encodeToString(text);
    }

    private Request build(String method, String route, RequestOptions given, RequestOptions.Body body) {
        if (!METHOD_OR_HEADER.matcher(method).matches())
            throw new IllegalArgumentException("The method is not a valid HTTP method.");
        var url = Address.build(baseUrl, route, given.path, given.query);

        // A header of the request takes the place of the same one of the client.
        Map<String, Header> headers = new LinkedHashMap<>();
        for (var list : List.of(options.headers, given.headers)) {
            for (var header : list) {
                // The value stays out of the message, because it can be a secret.
                if (!METHOD_OR_HEADER.matcher(header.name()).matches())
                    throw new IllegalArgumentException("A header has a name that is not valid.");
                if (header.value() == null
                        || !HEADER_VALUE.matcher(header.value()).matches())
                    throw new IllegalArgumentException(
                            "The header '%s' has a value that cannot be sent.".formatted(header.name()));
                headers.put(header.name().toLowerCase(Locale.ROOT), header);
            }
        }
        var ownType = headers.remove("content-type");
        if (ownType != null && given.isUpload())
            throw new IllegalArgumentException(
                    "Content-Type cannot be set for an upload, because it has to contain the boundary.");
        var all = new ArrayList<>(headers.values());
        if (ownType != null) all.add(ownType);
        else if (body.type() != null) all.add(new Header("Content-Type", body.type()));
        var timeout = given.timeout == null ? options.timeout : given.timeout;
        return new Request(method.toUpperCase(Locale.ROOT), url, all, body.content(), timeout);
    }
}
