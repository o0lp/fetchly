package com.o0lp.fetchly;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.function.BiConsumer;
import java.util.function.Consumer;
import java.util.function.Function;
import java.util.stream.Stream;
import java.util.stream.StreamSupport;
import org.junit.jupiter.api.DynamicTest;
import org.junit.jupiter.api.TestFactory;

/** Runs the cases of the spec folder, which the Fetchly of every language must pass. */
class SpecTest {
    private static Stream<DynamicTest> run(String file, Function<JsonObject, String> name, Consumer<JsonObject> check)
            throws IOException {
        var json = JsonParser.parseString(Files.readString(Path.of("../spec", file + ".json")));
        return StreamSupport.stream(json.getAsJsonArray().spliterator(), false)
                .map(JsonElement::getAsJsonObject)
                .map(item -> DynamicTest.dynamicTest(name.apply(item), () -> check.accept(item)));
    }

    private static String text(JsonObject item, String name) {
        return item.has(name) ? item.get(name).getAsString() : null;
    }

    private static void each(JsonObject item, String name, BiConsumer<String, String> action) {
        if (item.has(name))
            item.getAsJsonObject(name)
                    .entrySet()
                    .forEach(it -> action.accept(it.getKey(), it.getValue().getAsString()));
    }

    @TestFactory
    Stream<DynamicTest> addresses() throws IOException {
        return run("addresses", it -> text(it, "name"), item -> {
            var sent = new ArrayList<String>();
            var client = new Client(
                    text(item, "base"),
                    it -> it.transport(request -> {
                        sent.add(request.url());
                        return Reply.of(200);
                    }));
            Runnable call = () -> client.get(text(item, "route"), it -> {
                each(item, "path", it::path);
                if (item.has("query"))
                    for (var pair : item.getAsJsonArray("query")) {
                        var value = pair.getAsJsonArray().get(1);
                        it.query(
                                pair.getAsJsonArray().get(0).getAsString(),
                                value.isJsonNull() ? null : value.getAsString());
                    }
            });
            if (item.has("error")) assertThrows(IllegalArgumentException.class, call::run);
            else call.run();
            assertEquals(item.has("error") ? List.of() : List.of(text(item, "address")), sent);
        });
    }

    @TestFactory
    Stream<DynamicTest> bodies() throws IOException {
        return run("bodies", it -> text(it, "name"), item -> {
            var sent = new ArrayList<Request>();
            var client = new Client(
                    "https://shop.test",
                    it -> it.transport(request -> {
                        sent.add(request);
                        return Reply.of(200);
                    }));
            Consumer<RequestOptions> options = it -> {
                each(item, "headers", it::header);
                each(item, "form", it::form);
                if (item.has("body")) it.body(text(item, "body"));
                if (item.has("file")) it.file("file", "a.txt", new byte[] {97}, null);
            };
            if (item.has("error")) {
                assertThrows(IllegalArgumentException.class, () -> client.post("x", options));
                assertEquals(List.of(), sent);
                return;
            }
            assertEquals(text(item, "sent"), client.post("x", options).sentBody());
            var types = sent.get(0).headers().stream()
                    .filter(it -> it.name().equalsIgnoreCase("content-type"))
                    .map(Header::value)
                    .toList();
            assertEquals(item.has("contentType") ? List.of(text(item, "contentType")) : List.of(), types);
        });
    }

    @TestFactory
    Stream<DynamicTest> data() throws IOException {
        return run("data", it -> text(it, "status") + " " + text(it, "type") + " " + text(it, "body"), item -> {
            var reply = Reply.of(item.get("status").getAsInt(), text(item, "body"))
                    .header("Content-Type", text(item, "type"));
            var data = new Client("https://shop.test", it -> it.transport(request -> reply))
                    .get("")
                    .data(int[].class);
            assertEquals(item.get("hasData").getAsBoolean(), data.isPresent());
            data.ifPresent(it -> assertEquals(1, it[0]));
        });
    }

    @TestFactory
    Stream<DynamicTest> reports() throws IOException {
        return run("reports", it -> text(it, "name"), item -> {
            var request = item.getAsJsonObject("request");
            var response = new Client(null, it -> it.transport(sent -> reply(item)))
                    .request(text(request, "method"), text(request, "address"), it -> {
                        each(request, "headers", it::header);
                        each(request, "form", it::form);
                        if (request.has("body")) it.body(text(request, "body"));
                        if (request.has("file")) {
                            var file = request.getAsJsonObject("file");
                            it.file(text(file, "field"), text(file, "name"), new byte[] {97}, text(file, "type"));
                        }
                    });
            if (item.has("curl")) assertEquals(text(item, "curl"), response.toCurl());
            if (!item.has("report")) return;
            var expected = item.getAsJsonArray("report").asList().stream()
                    .map(JsonElement::getAsString)
                    .toList();
            var report = item.has("expected") ? response.toBugReport(text(item, "expected")) : response.toBugReport();
            assertEquals(
                    String.join("\n", expected),
                    report.replaceAll("after \\d+ ms", "after {time} ms")
                            .replaceAll("\\d{4}-\\d\\d-\\d\\d \\d\\d:\\d\\d:\\d\\d UTC", "{date} UTC"));
        });
    }

    private static Reply reply(JsonObject item) {
        if (!item.has("response")) return Reply.of(200);
        var answer = item.getAsJsonObject("response");
        var body = text(answer, "body");
        var reply = Reply.of(answer.get("status").getAsInt(), body);
        if (answer.has("headers"))
            for (var header : answer.getAsJsonObject("headers").entrySet())
                reply = reply.header(header.getKey(), header.getValue().getAsString());
        var length = body.getBytes(StandardCharsets.UTF_8).length;
        return reply.header("Content-Type", text(answer, "type")).header("Content-Length", String.valueOf(length));
    }
}
