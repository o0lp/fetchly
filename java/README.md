# Fetchly for Java

HTTP for API tests. A failed call becomes a bug report that you can paste into Jira, Azure Boards or a GitHub issue as it is.

> **Not released yet.** The package will be `com.o0lp:fetchly` on Maven Central. Until then, build it from a copy of this repository: run `mvn install` in `java`.

```xml
<dependency>
  <groupId>com.o0lp</groupId>
  <artifactId>fetchly</artifactId>
  <version>0.1.0</version>
  <scope>test</scope>
</dependency>
```

```java
import static org.junit.jupiter.api.Assertions.assertEquals;

import com.o0lp.fetchly.Client;
import java.util.Map;
import org.junit.jupiter.api.Test;

class TodoTest {
    final Client api = new Client("https://practice-automation.o0lp.com/api");

    @Test
    void aTodoIsCreated() {
        var response = api.post("todos", it -> it.json(Map.of("title", "Buy milk")));

        assertEquals(201, response.status(), () -> response.toBugReport("201 Created"));
        assertEquals("todo", response.json(Map.class).get("status"));
    }
}
```

It runs as it is, against our [practice site](https://practice-automation.o0lp.com), which is made for trying out tests. Send an empty title, and the message has everything that a developer needs. This one is shortened:

````markdown
# POST https://practice-automation.o0lp.com/api/todos: 422 Unprocessable Entity

## Steps to reproduce

Send this request:

```shell
curl 'https://practice-automation.o0lp.com/api/todos' \
  -H 'Content-Type: application/json; charset=utf-8' \
  --data-raw '{"title":""}'
```

## Expected result

201 Created

## Actual result

422 Unprocessable Entity

```text
> POST https://practice-automation.o0lp.com/api/todos
> Content-Type: application/json; charset=utf-8

{"title":""}

< 422 Unprocessable Entity, after 336 ms
< Content-Type: application/problem+json

{"title":"Validation failed","status":422,"errors":[{"field":"title","message":"Required."}]}
```

- **Sent:** 2026-12-30 01:52:11 UTC
````

Fetchly needs Java 17 or later and no other package. It works with JUnit, TestNG and every other test framework. For JSON, it uses the library that your project has: **Jackson 3, Jackson 2 or Gson**.

## Send a request

```java
api.get("products/{id}", it -> it.path("id", 1)); // /api/products/1
api.get("products", it -> it.query("category", "Bags").query("limit", 5)); // a list repeats the name
api.post("todos", it -> it.json(todo)); // a record, an object of your own, a Map or a List
api.post("form", it -> it.form("name", "Ann"));
api.post("uploads", it -> it.file("file", Path.of("note.txt")));
api.get("products", it -> it.header("Authorization", "Bearer " + token));
api.get("delay/100", it -> it.timeout(Duration.ofSeconds(5))); // for the whole request
new Client().get("https://practice-automation.o0lp.com/api/health"); // without a base address

var admin = new Client("https://shop.test/api", it -> it.header("Authorization", Client.basicAuth("ann", password)));
```

- **The base address keeps its path.** `https://shop.test/api` and `/products` become `https://shop.test/api/products`.
- **A mistake in a path parameter is an error,** because an empty one would silently call another address.
- **A client never changes,** so tests that run at the same time can share it.

## Check the response

| Part | What it is |
|---|---|
| `status()`, `isSuccess()`, `reason()` | `201`, whether it is 2xx, and `"Created"` |
| `text()`, `body()`, `json(Todo.class)` | The body as text, as bytes, and read as JSON. Fields that your class doesn't have are left out. |
| `data(Todo.class)` | An `Optional` with the JSON of a 2xx or 409 response, and an empty one for all others |
| `header(name)`, `headers()`, `url()`, `elapsed()` | One header or all, the address after redirects, and the time |
| `toBugReport(expected)`, `toCurl()` | The report, or only the command that repeats the request |
| `ensureSuccess()` | For setup calls: throws `StatusException` with the report when the status isn't 2xx |

A 404 or 500 is an ordinary response. Only a request without a response throws: `RequestException`, or `RequestTimeoutException` when time ran out. None of them has to be declared.

## Record every request of a test

```java
try (var recorder = ExchangeRecorder.start()) {
    runTheCheckout();
    recorder.exchanges().forEach(it -> System.out.println(it.toBugReport()));
}
```

It also has requests that got no response. Tests that run at the same time don't see each other's requests.

## What is masked

Reports mask values by **name**: headers such as `Authorization` and `Cookie`, query values, JSON properties and form fields such as `password` and `access_token`. Not masked are URL paths, secrets under another name, and personal data. Masking is a safety net, so use test accounts and look at a report before it leaves your team.

Replace `[REDACTED]` before you run a command. Bodies are cut after 4096 characters, and the report says so.

## Good to know

- **Nothing happens by itself:** no log and no cookies between requests, and no second try of a request that failed. Only Java itself repeats a `GET` when the server had just closed a connection that was idle.
- **Redirects** are followed, up to 50. `Authorization` is not sent along, and neither are other secret headers to another site. Turn it off with `followRedirects(false)`.
- **Proxies** come from the system properties of Java, such as `https.proxyHost`, or from `proxy(...)`. Java doesn't read `HTTPS_PROXY`.
- **A server with its own certificate** needs `tls(sslContext)`.
- **Headers** can only have plain characters, because Java's HTTP client can't send others. It also sets `Host`, `Content-Length` and `Connection` itself.
- **Another JSON library,** or settings of your own: give the client a `JsonCodec` with `json(...)`.
- **For unit tests without a network:** `new Client("https://shop.test", it -> it.transport(request -> Reply.of(200, "{}")))`.

## Working on it

```shell
cd java
mvn spotless:check verify
```

[`spec/`](https://github.com/o0lp/fetchly/tree/main/spec) has the cases that Fetchly must pass in every language. Read it before you change how a request is built or what a report says.
