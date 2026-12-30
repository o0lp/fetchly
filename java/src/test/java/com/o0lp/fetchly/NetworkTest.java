package com.o0lp.fetchly;

import static org.junit.jupiter.api.Assertions.assertArrayEquals;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import com.sun.net.httpserver.Headers;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;
import com.sun.net.httpserver.HttpsConfigurator;
import com.sun.net.httpserver.HttpsServer;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.net.InetSocketAddress;
import java.net.ProxySelector;
import java.net.ServerSocket;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.KeyStore;
import java.time.Duration;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.Executors;
import java.util.stream.Collectors;
import java.util.zip.GZIPOutputStream;
import javax.net.ssl.KeyManagerFactory;
import javax.net.ssl.SSLContext;
import javax.net.ssl.TrustManagerFactory;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.io.TempDir;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.ValueSource;

/** Sends real requests to a server on this computer. */
class NetworkTest {
    private record Seen(String method, URI address, Headers headers, String body) {
        String header(String name) {
            return headers.getFirst(name);
        }
    }

    private final List<Seen> seen = new CopyOnWriteArrayList<>();
    private final Client client = new Client();
    private HttpServer server;
    private String url;

    @BeforeEach
    void start() throws IOException {
        server = HttpServer.create(new InetSocketAddress("127.0.0.1", 0), 0);
        url = "http://" + listen(server);
    }

    private String listen(HttpServer server) {
        server.createContext("/", this::answer);
        server.setExecutor(Executors.newCachedThreadPool(work -> {
            var thread = new Thread(work);
            thread.setDaemon(true);
            return thread;
        }));
        server.start();
        return "127.0.0.1:" + server.getAddress().getPort();
    }

    @AfterEach
    void stop() {
        server.stop(0);
    }

    private void answer(HttpExchange call) throws IOException {
        var body = call.getRequestBody().readAllBytes();
        var address = call.getRequestURI();
        seen.add(new Seen(
                call.getRequestMethod(), address, call.getRequestHeaders(), new String(body, StandardCharsets.UTF_8)));
        var path = address.getRawPath().substring(1).split("/");
        var headers = call.getResponseHeaders();
        switch (path[0]) {
            case "redirect" -> {
                headers.add("Location", path[2].replace("%7C", "/"));
                call.sendResponseHeaders(Integer.parseInt(path[1]), -1);
            }
            case "loop" -> {
                headers.add("Location", "/loop");
                call.sendResponseHeaders(302, -1);
            }
            case "drip" -> {
                call.sendResponseHeaders(200, 1000);
                try {
                    for (var count = 0; count < 100; count++) {
                        call.getResponseBody().write('x');
                        call.getResponseBody().flush();
                        Thread.sleep(30);
                    }
                } catch (InterruptedException error) {
                    Thread.currentThread().interrupt();
                }
            }
            case "short" -> {
                call.sendResponseHeaders(200, 10);
                call.getResponseBody().write("abc".getBytes(StandardCharsets.UTF_8));
                call.getResponseBody().flush();
            }
            case "cookies" -> {
                headers.add("Set-Cookie", "a=1");
                headers.add("Set-Cookie", "b=2");
                call.sendResponseHeaders(200, -1);
            }
            case "zip" -> {
                var packed = new ByteArrayOutputStream();
                try (var zip = new GZIPOutputStream(packed)) {
                    zip.write("unpacked".getBytes(StandardCharsets.UTF_8));
                }
                headers.add("Content-Encoding", "gzip");
                call.sendResponseHeaders(200, packed.size());
                packed.writeTo(call.getResponseBody());
            }
            default -> {
                var isEmpty = body.length == 0 || call.getRequestMethod().equals("HEAD");
                call.sendResponseHeaders(200, isEmpty ? -1 : body.length);
                if (!isEmpty) call.getResponseBody().write(body);
            }
        }
        call.close();
    }

    @ParameterizedTest
    @ValueSource(strings = {"GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "PURGE"})
    void reachesTheServer(String method) {
        var response = client.request(method, url + "/x", it -> it.header("X-Trace", "7"));
        assertEquals(200, response.status());
        assertTrue(response.isSuccess());
        assertEquals("OK", response.reason());
        assertEquals(url + "/x", response.url());
        assertTrue(response.elapsed().toNanos() > 0);
        assertEquals(method, seen.get(0).method);
        assertEquals("/x", seen.get(0).address.toString());
        assertEquals("7", seen.get(0).header("X-Trace"));
        if (method.equals("POST")) assertEquals("0", seen.get(0).header("Content-Length"));
        if (method.equals("GET")) assertNull(seen.get(0).header("Content-Length"));
    }

    @Test
    void aBodyArrivesWithEachMethod() {
        var value = Map.of("name", "é", "big", "x".repeat(200_000));
        for (var method : List.of("GET", "POST", "DELETE"))
            assertEquals(
                    value, client.request(method, url, it -> it.json(value)).json(Map.class));
        assertArrayEquals(
                new byte[] {0, (byte) 255},
                client.put(url, it -> it.body(new byte[] {0, (byte) 255})).body());
    }

    @ParameterizedTest
    @CsvSource({"302,POST,GET", "303,PUT,GET", "302,PUT,PUT", "307,POST,POST", "301,HEAD,HEAD"})
    void followsARedirect(int status, String method, String following) {
        var response = client.request(
                method,
                url + "/redirect/" + status + "/%7Cend",
                it -> it.body("{}").header("Authorization", "x").header("Cookie", "a=1"));
        assertEquals(200, response.status());
        assertEquals(url + "/end", response.url());
        var sent = seen.get(1);
        assertEquals(following, sent.method);
        assertEquals("/end", sent.address.toString());
        assertEquals(following.equals("GET") ? "" : "{}", sent.body);
        assertEquals(following.equals("GET"), sent.header("Content-Type") == null);
        assertNull(sent.header("Authorization"));
        assertEquals("a=1", sent.header("Cookie"));
    }

    @Test
    void secretHeadersStayAwayFromAnotherSite() {
        var other = url.replace("127.0.0.1", "localhost").replace("/", "%7C");
        client.get(
                url + "/redirect/302/" + other + "%7Cend",
                it -> it.header("X-Api-Key", "hidden")
                        .header("Cookie", "hidden")
                        .header("X-Trace", "7"));
        assertEquals("7", seen.get(1).header("X-Trace"));
        assertFalse(seen.get(1).headers.values().toString().contains("hidden"));
    }

    @Test
    void redirectsCanBeOffAndHaveAnEnd() {
        var other = new Client(url, it -> it.followRedirects(false));
        assertEquals("/end", other.get("redirect/302/%7Cend").header("location"));
        seen.clear();
        assertEquals(302, client.get(url + "/loop").status());
        assertEquals(50, seen.size());
        // Somewhere else than HTTP is not followed, and stays a response that a test can check.
        assertEquals(302, client.get(url + "/redirect/302/file:%7C%7Cetc").status());
        assertThrows(RequestException.class, () -> client.get(url + "/redirect/302/http:%7C%7C%7C"));
    }

    @Test
    void aTimeoutCountsForTheWholeRequest() {
        var begin = System.nanoTime();
        try (var recorder = ExchangeRecorder.start()) {
            var error = assertThrows(
                    RequestTimeoutException.class,
                    () -> client.get(url + "/drip?token=hidden", it -> it.timeout(Duration.ofMillis(300))));
            assertEquals(
                    "GET " + url + "/drip?token=[REDACTED] got no response within 0.3 seconds.", error.getMessage());
            assertEquals(
                    "no response (TimeoutException: timed out)",
                    recorder.exchanges().get(0).outcome());
        }
        assertTrue(System.nanoTime() - begin < 2e9);
    }

    @Test
    void anInterruptEndsARequest() {
        var test = Thread.currentThread();
        var alarm = new Thread(() -> {
            try {
                Thread.sleep(200);
                test.interrupt();
            } catch (InterruptedException error) {
                // Not needed any more.
            }
        });
        alarm.start();
        var error = assertThrows(RequestException.class, () -> client.get(url + "/drip"));
        assertTrue(Thread.interrupted());
        assertTrue(error.getMessage().endsWith("got no response (the thread was interrupted)."), error.getMessage());
    }

    @Test
    void aFailedConnectionSaysSo() throws IOException {
        int port;
        try (var socket = new ServerSocket(0)) {
            port = socket.getLocalPort();
        }
        var refused = assertThrows(RequestException.class, () -> client.get("http://127.0.0.1:" + port));
        assertEquals(
                "GET http://127.0.0.1:%d/ got no response (ConnectException: could not connect).".formatted(port),
                refused.getMessage());
    }

    @Test
    void anUnknownHostSaysSo() {
        var direct = new Client(null, it -> it.proxy(ProxySelector.of(null)));
        var error = assertThrows(RequestException.class, () -> direct.get("http://shop.invalid"));
        assertTrue(error.getMessage().endsWith("(ConnectException: the host is not known)."), error.getMessage());
    }

    @Test
    void halfAResponseIsAnError() {
        assertThrows(RequestException.class, () -> client.get(url + "/short"));
    }

    @Test
    void repeatedHeadersAreAllThere() {
        var response = client.get(url + "/cookies");
        assertEquals("a=1", response.header("SET-COOKIE"));
        assertEquals(List.of("a=1", "b=2"), response.headers().allValues("set-cookie"));
        assertNull(response.header("X-None"));
    }

    @Test
    void aPackedBodyIsUnpacked() {
        assertEquals("unpacked", client.get(url + "/zip").text());
    }

    @Test
    void aProxyGetsTheRequest() {
        var other = new Client("http://user:hidden@shop.test", it -> it.proxy(ProxySelector.of(server.getAddress())));
        assertTrue(other.get("x?a=1").isSuccess());
        assertEquals("http://shop.test/x?a=1", seen.get(0).address.toString());
        assertEquals("shop.test", seen.get(0).header("Host"));
        assertNull(seen.get(0).header("Authorization"));
    }

    @Test
    void requestsAtTheSameTimeAreAllRecorded() {
        var api = new Client(url);
        var methods = List.of("DELETE", "GET", "HEAD", "PATCH", "POST", "PUT");
        try (var recorder = ExchangeRecorder.start()) {
            var threads = methods.stream()
                    .map(method -> new Thread(() -> api.request(method, method, it -> {})))
                    .toList();
            threads.forEach(Thread::start);
            for (var thread : threads) {
                try {
                    thread.join();
                } catch (InterruptedException error) {
                    throw new IllegalStateException(error);
                }
            }
            assertEquals(
                    methods,
                    recorder.exchanges().stream().map(Exchange::method).sorted().collect(Collectors.toList()));
        }
    }

    @Test
    void theCertificateIsCheckedAndARedirectNeverLeavesHttps(@TempDir Path folder) throws Exception {
        var tls = certificate(folder.resolve("test.p12"));
        var safe = HttpsServer.create(new InetSocketAddress("127.0.0.1", 0), 0);
        safe.setHttpsConfigurator(new HttpsConfigurator(tls));
        var address = "https://" + listen(safe);
        try {
            var error = assertThrows(RequestException.class, () -> client.get(address));
            assertTrue(error.getMessage().contains("(SSLHandshakeException: "), error.getMessage());
            seen.clear();
            var api = new Client(address, it -> it.tls(tls));
            assertEquals("a", api.post("x", it -> it.body("a")).text());
            assertEquals(302, api.get("redirect/302/" + url.replace("/", "%7C")).status());
            assertEquals(2, seen.size());
        } finally {
            safe.stop(0);
        }
    }

    /** Makes a certificate with the keytool of this Java. */
    private static SSLContext certificate(Path file) throws Exception {
        var password = "password".toCharArray();
        var tool = Path.of(System.getProperty("java.home"), "bin", "keytool").toString();
        var command = List.of(
                tool,
                "-genkeypair",
                "-alias",
                "test",
                "-keyalg",
                "RSA",
                "-dname",
                "CN=test",
                "-ext",
                "san=ip:127.0.0.1",
                "-validity",
                "2",
                "-storetype",
                "PKCS12",
                "-keystore",
                file.toString(),
                "-storepass",
                "password");
        var process = new ProcessBuilder(command).redirectErrorStream(true).start();
        var output = new String(process.getInputStream().readAllBytes(), StandardCharsets.UTF_8);
        assertEquals(0, process.waitFor(), output);

        var own = KeyStore.getInstance("PKCS12");
        try (var stream = Files.newInputStream(file)) {
            own.load(stream, password);
        }
        var trusted = KeyStore.getInstance("PKCS12");
        trusted.load(null, null);
        trusted.setCertificateEntry("test", own.getCertificate("test"));
        var keys = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm());
        keys.init(own, password);
        var trust = TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm());
        trust.init(trusted);
        var context = SSLContext.getInstance("TLS");
        context.init(keys.getKeyManagers(), trust.getTrustManagers(), null);
        return context;
    }
}
