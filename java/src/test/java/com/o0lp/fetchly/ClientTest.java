package com.o0lp.fetchly;

import static org.junit.jupiter.api.Assertions.assertArrayEquals;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertInstanceOf;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertSame;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTimeoutPreemptively;
import static org.junit.jupiter.api.Assertions.assertTrue;

import com.google.gson.reflect.TypeToken;
import java.io.IOException;
import java.net.ConnectException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.time.Duration;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Date;
import java.util.List;
import java.util.Map;
import java.util.function.Consumer;
import java.util.stream.Stream;
import org.junit.jupiter.api.DynamicTest;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.TestFactory;
import org.junit.jupiter.api.io.TempDir;

/** What the shared cases can't hold and needs no network: JSON, mistakes, secrets and recording. */
class ClientTest {
    record Todo(int id, String title) {}

    private static Client stub(Reply reply) {
        return new Client("https://shop.test", it -> it.transport(request -> reply));
    }

    private static Client stub() {
        return stub(Reply.of(200));
    }

    @Test
    void valuesInAnAddress() {
        var response = stub().get(
                        "{id}",
                        it -> it.path("id", 7)
                                .query("size", List.of(1, 2.5))
                                .query("on", true)
                                .query("none", null));
        assertEquals("https://shop.test/7?size=1&size=2.5&on=true&none=", response.url());
    }

    @TestFactory
    Stream<DynamicTest> addressesOfJava() {
        // Java refuses these characters in an address, and browsers do not.
        return Map.of(
                        "https://shop.test/a|b[1]?x={y}|^#a b", "https://shop.test/a%7Cb%5B1%5D?x=%7By%7D%7C%5E#a%20b",
                        "https://münchen.test:8443/100%", "https://xn--mnchen-3ya.test:8443/100%25",
                        "http://[::1]:80\\a", "http://[::1]/a",
                        "https://me:p@ss@shop.test/", "https://me:p%40ss@shop.test/")
                .entrySet()
                .stream()
                .map(it -> DynamicTest.dynamicTest(
                        it.getKey(), () -> assertEquals(it.getValue(), Address.parse(it.getKey()))));
    }

    @TestFactory
    Stream<DynamicTest> redirects() {
        return Map.of(
                        "/x", "https://shop.test:1/x",
                        "x?b=2", "https://shop.test:1/api/x?b=2",
                        "?b=2", "https://shop.test:1/api/orders?b=2",
                        "../x", "https://shop.test:1/x",
                        "//other.test/x", "https://other.test/x",
                        "HTTP://other.test", "http://other.test/",
                        "#top", "https://shop.test:1/api/orders?a=1",
                        "file:///etc", "none")
                .entrySet()
                .stream()
                .map(it -> DynamicTest.dynamicTest(
                        it.getKey(),
                        () -> assertEquals(
                                it.getValue(),
                                Address.resolve("https://shop.test:1/api/orders?a=1", it.getKey())
                                        .orElse("none"))));
    }

    @TestFactory
    Stream<DynamicTest> jsonLibraries() {
        return Stream.of(new Codecs.Jackson3(), new Codecs.Jackson2(), new Codecs.WithGson())
                .map(codec -> DynamicTest.dynamicTest(codec.getClass().getSimpleName(), () -> {
                    var api = new Client(
                            "https://shop.test",
                            it -> it.json(codec)
                                    .transport(request -> Reply.of(200, "[{\"id\":7,\"title\":\"é\",\"more\":[1]}]")));
                    var response = api.post("todos", it -> it.json(new Todo(7, "Tom's <chair>")));
                    assertEquals("{\"id\":7,\"title\":\"Tom's <chair>\"}", response.sentBody());
                    assertEquals(new Todo(7, "é"), response.json(Todo[].class)[0]);
                    List<Todo> todos = response.json(new TypeToken<List<Todo>>() {}.getType());
                    assertEquals(List.of(new Todo(7, "é")), todos);
                    assertThrows(RuntimeException.class, () -> response.json(Todo.class));
                    assertNull(api.post("todos", it -> it.json(null)).sentBody());
                }));
    }

    @Test
    void aDateIsAText() {
        for (var codec : List.of(new Codecs.Jackson3(), new Codecs.Jackson2()))
            assertTrue(
                    codec.write(Map.of("due", new Date(0))).startsWith("{\"due\":\"1970-01-01T00:00:00"),
                    codec.getClass().getSimpleName());
    }

    @Test
    void aProjectWithoutAJsonLibraryIsTold() {
        var error = assertThrows(IllegalStateException.class, () -> new Codecs.Missing().write(1));
        assertTrue(error.getMessage().contains("Add Jackson or Gson"));
    }

    @Test
    void aHeaderOfTheRequestWins() {
        var client = new Client(
                "https://shop.test",
                it -> it.header("X-Trace", "client").header("Accept", "a").transport(request -> Reply.of(200)));
        var text =
                client.get("", it -> it.header("x-trace", "request")).exchange().toString();
        assertTrue(text.contains("> x-trace: request\n") && text.contains("> Accept: a\n"), text);
        assertFalse(text.contains("client"), text);
    }

    @Test
    void aBadHeaderNeverShowsItsValue() {
        for (var value : List.of("hidden\r\nX: 1", "hidden€", "hiddené")) {
            var error =
                    assertThrows(IllegalArgumentException.class, () -> stub().get("", it -> it.header("X-Key", value)));
            assertEquals("The header 'X-Key' has a value that cannot be sent.", error.getMessage());
        }
    }

    @TestFactory
    Stream<DynamicTest> mistakes() {
        Map<String, Runnable> mistakes = Map.of(
                "one body", () -> stub().post("", it -> it.body("a").body("b")),
                "form or a file", () -> stub().post("", it -> it.body("a").form("a", 1)),
                "timeout", () -> stub().get("", it -> it.timeout(Duration.ZERO)),
                "HTTP method", () -> stub().request("GET /x", "", it -> {}),
                "a name", () -> stub().get("", it -> it.header("a b", "1")),
                "no base URL", () -> new Client().get("orders"),
                "address of its own", () -> stub().get("localhost:5000/orders"),
                "not valid", () -> new Client().get("https:///x?token=hidden"),
                "colon", () -> Client.basicAuth("a:b", "c"));
        return mistakes.entrySet().stream()
                .map(it -> DynamicTest.dynamicTest(it.getKey(), () -> {
                    var error = assertThrows(IllegalArgumentException.class, it.getValue()::run);
                    assertTrue(error.getMessage().contains(it.getKey()), error.getMessage());
                    assertNull(error.getCause());
                }));
    }

    @Test
    void anUploadHasItsFiles(@TempDir Path folder) throws IOException {
        var file = Files.writeString(folder.resolve("note.txt"), "2");
        var sent = new ArrayList<Request>();
        var client = new Client(
                "https://shop.test",
                it -> it.transport(request -> {
                    sent.add(request);
                    return Reply.of(200);
                }));
        var response = client.post(
                "",
                it -> it.form("title", "é")
                        .file("photo", "é\"b.png", new byte[] {0, 13, 10}, "image/png")
                        .file("photo", file));
        assertNull(response.sentBody());
        var type = sent.get(0).headers().get(0).value();
        var boundary = type.substring(type.indexOf("boundary=") + 9);
        var start = "--" + boundary + "\r\nContent-Disposition: form-data; name=";
        assertEquals(
                start + "\"title\"\r\n\r\né\r\n"
                        + start + "\"photo\"; filename=\"é%22b.png\"\r\nContent-Type: image/png\r\n\r\n\0\r\n\r\n"
                        + start + "\"photo\"; filename=\"note.txt\"\r\nContent-Type: text/plain\r\n\r\n2\r\n--"
                        + boundary + "--\r\n",
                new String(sent.get(0).body(), StandardCharsets.UTF_8));
    }

    @Test
    void textFollowsTheCharset() {
        var latin = Reply.of(200, "é".getBytes(StandardCharsets.ISO_8859_1));
        assertEquals(
                "é",
                stub(latin.header("content-type", "text/plain; charset=ISO-8859-1"))
                        .get("")
                        .text());
        assertEquals("é", stub(Reply.of(200, "\ufeffé")).get("").text());
        var unknown = Reply.of(200, "é").header("Content-Type", "text/plain; charset=unknown");
        assertEquals("é", stub(unknown).get("").text());
        assertArrayEquals(new byte[] {(byte) 0xe9}, stub(latin).get("").body());
    }

    @Test
    void ensureSuccessThrowsTheReport() {
        var passed = stub(Reply.of(204)).get("");
        assertSame(passed, passed.ensureSuccess());
        var failed = stub(Reply.of(409, "taken")).get("users");
        var error = assertThrows(StatusException.class, failed::ensureSuccess);
        assertTrue(error.getMessage().startsWith("GET https://shop.test/users returned 409 Conflict in "));
        assertTrue(error.getMessage().contains("\n\n# GET https://shop.test/users: 409 Conflict\n"));
        assertTrue(error.getMessage().contains("\ntaken\n"));
        assertSame(failed, error.response());
    }

    @Test
    void nothingShowsASecretByAccident() {
        var seen = new ArrayList<Object>();
        var client = new Client(
                "https://me:hidden@shop.test",
                it -> it.header("Authorization", "hidden")
                        .timeout(Client.NO_LIMIT)
                        .transport(request -> {
                            seen.add(request);
                            seen.addAll(request.headers());
                            return Reply.of(299, "{\"token\":\"hidden\"}").header("Set-Cookie", "hidden");
                        }));
        var response = client.post("a?key=hidden", it -> it.json(Map.of("password", "hidden")));
        seen.addAll(List.of(response, response.exchange(), client));
        assertFalse(seen.toString().contains("hidden"), seen.toString());
        assertEquals("POST https://shop.test/a?key=[REDACTED]: 299", response.toString());
    }

    @Test
    void aLongBodyIsCutAndASecretAtTheCutStaysOut() {
        var body = "{\"a\":\"" + "x".repeat(4070) + "\",\"token\":\"hidden-secret\"}";
        var response = stub(Reply.of(200, body)).post("", it -> it.body(body));
        assertFalse(response.toBugReport().contains("hid"));
        assertTrue(response.toCurl().endsWith("\n# The body is longer than this and was cut."));
        assertTrue(response.exchange().toString().contains("... (%d characters in total)".formatted(body.length())));
    }

    @Test
    void maskingIsFastAndNeverRunsOutOfStack() {
        var bodies = List.of(
                "\"".repeat(4096),
                "\"a\":\"" + "\\".repeat(4090),
                "\"token\":\"" + "\\\"".repeat(2040),
                "{\"tokens\":" + "[".repeat(4000),
                "a=".repeat(2048),
                "&".repeat(4096));
        assertTimeoutPreemptively(Duration.ofSeconds(2), () -> {
            for (var body : bodies) stub(Reply.of(200, body)).get("").toBugReport();
        });
    }

    @Test
    void aRecordingHasEveryRequestOfItsOwnTest() throws InterruptedException {
        var client = stub();
        var outer = new ArrayList<String>();
        client.get("before");
        var others = new ArrayList<String>();
        var stop = ExchangeRecorder.recordAll(it -> others.add(it.address()));
        try (var first = ExchangeRecorder.start(it -> outer.add(it.address()))) {
            client.get("one");
            try (var second = ExchangeRecorder.start()) {
                client.get("two");
                assertEquals(1, second.exchanges().size());
            }
            var thread = new Thread(() -> client.get("three"));
            thread.start();
            thread.join();
            assertEquals(
                    outer, first.exchanges().stream().map(Exchange::address).toList());
        }
        client.get("after");
        stop.run();
        client.get("later");
        assertEquals(List.of("https://shop.test/after"), others);
        assertEquals(List.of("https://shop.test/one", "https://shop.test/three"), outer);
    }

    @Test
    void aRequestWithoutAResponseIsRecorded() {
        var client = new Client(
                "https://shop.test",
                it -> it.transport(request -> {
                    throw new ConnectException();
                }));
        try (var recorder = ExchangeRecorder.start()) {
            var error = assertThrows(RequestException.class, () -> client.get("?token=hidden"));
            var reason = "ConnectException: could not connect";
            assertEquals(
                    "GET https://shop.test/?token=[REDACTED] got no response (%s).".formatted(reason),
                    error.getMessage());
            assertInstanceOf(ConnectException.class, error.getCause());
            var exchange = recorder.exchanges().get(0);
            assertTrue(exchange.status().isEmpty());
            assertTrue(exchange.toBugReport().contains("## Actual result\n\nno response (" + reason + ")\n"));
        }
    }

    @Test
    void anInterruptedThreadStaysInterrupted() {
        var client = new Client(
                "https://shop.test",
                it -> it.transport(request -> {
                    throw new InterruptedException();
                }));
        assertThrows(RequestException.class, () -> client.get(""));
        assertTrue(Thread.interrupted());
    }

    @Test
    void basicAuth() {
        assertEquals("Basic bWU6cMOkOnNz", Client.basicAuth("me", "pä:ss"));
    }

    @Test
    void everyMethodHasItsName() {
        var sent = new ArrayList<String>();
        var client = new Client(
                "https://shop.test",
                it -> it.transport(request -> {
                    sent.add(request.method());
                    return Reply.of(200);
                }));
        List<Consumer<String>> calls =
                List.of(client::get, client::post, client::put, client::patch, client::delete, client::head);
        calls.forEach(it -> it.accept(""));
        assertEquals(Arrays.asList("GET", "POST", "PUT", "PATCH", "DELETE", "HEAD"), sent);
    }
}
