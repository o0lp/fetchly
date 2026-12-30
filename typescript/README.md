# Fetchly for TypeScript

HTTP for API tests. A failed call becomes a bug report that you can paste into Jira, Azure Boards or a GitHub issue as it is.

> **Not released yet.** The package will be `@o0lp/fetchly` on npm. Until then, build it from a copy of this repository: run `npm ci && npm pack` in `typescript`, and install the file that it makes.

```ts
import { Client } from "@o0lp/fetchly";
import { expect, test } from "vitest";

const api = new Client("https://practice-automation.o0lp.com/api");

test("a to-do is created", async () => {
    const response = await api.post("todos", { json: { title: "Buy milk" } });

    expect(response.status, response.toBugReport("201 Created")).toBe(201);
    expect(response.json().status).toBe("todo");
});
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

Fetchly needs Node.js 22.21, 24.5 or later and no other package. It works from TypeScript and JavaScript, with `import` and `require`, in every test runner. For TypeScript, also install `@types/node`.

## Send a request

```ts
await api.get("products/{id}", { path: { id: 1 } }); // /api/products/1
await api.get("products", { query: { category: "Bags", limit: 5 } }); // a list repeats the name
await api.post("todos", { json: todo });
await api.post("form", { form: { name: "Ann" } });
await api.post("uploads", { files: { file: new File(["hello"], "note.txt", { type: "text/plain" }) } });
await api.get("products", { headers: { Authorization: `Bearer ${token}` } }); // or for all, in Client
await api.get("delay/100", { timeout: 5000 }); // milliseconds, for the whole request
await get("https://practice-automation.o0lp.com/api/health"); // import { get } from "@o0lp/fetchly"
```

- **`signal`** cancels a request, for example when a test runner ends the test.
- **`basicAuth(user, password)`** writes the value of an `Authorization` header.
- **The base address keeps its path.** `https://shop.test/api` and `/products` become `https://shop.test/api/products`.
- **A mistake in a path parameter is an error,** because an empty one would silently call another address.

## Check the response

| Part                                | What it is                                                                         |
| ----------------------------------- | ---------------------------------------------------------------------------------- |
| `status`, `ok`, `reason`            | `201`, whether it is 2xx, and `"Created"`                                          |
| `text`, `body`, `json<T>()`         | The body as text, as bytes, and read as JSON. The type is yours and isn't checked. |
| `data<T>()`                         | The JSON of a 2xx or 409 response, and `undefined` for all others                  |
| `headers`, `url`, `elapsed`         | `Headers`, the address after redirects, and milliseconds                           |
| `toBugReport(expected)`, `toCurl()` | The report, or only the command that repeats the request                           |
| `ensureSuccess()`                   | For setup calls: throws `StatusError` with the report when the status isn't 2xx    |

A 404 or 500 is an ordinary response. Only a request without a response throws: `RequestError`, or `RequestTimeoutError` when time ran out.

## Record every request of a test

```ts
import { record } from "@o0lp/fetchly";

await record(async (exchanges) => {
    await runTheCheckout();
    console.log(exchanges.at(-1)?.toBugReport());
});
```

It also has requests that got no response. Tests that run at the same time don't see each other's requests.

## What is masked

Reports mask values by **name**: headers such as `Authorization` and `Cookie`, query values, JSON properties and form fields such as `password` and `access_token`. Not masked are URL paths, secrets under another name, and personal data. Masking is a safety net, so use test accounts and look at a report before it leaves your team.

Replace `[REDACTED]` before you run a command. Bodies are cut after 4096 characters, and the report says so.

## Good to know

- **Nothing happens by itself:** no retries, no log and no cookies between requests.
- **Redirects** are followed, up to 50. `Authorization` is not sent along, and neither are other secret headers to another site. Turn it off with `followRedirects: false`.
- **Proxies** come from `HTTPS_PROXY`, `HTTP_PROXY` and `NO_PROXY`.
- **A server with its own certificate** needs `new Client(url, { tls: { ca } })`.
- **Each request opens a connection of its own,** over HTTP/1.1. This is a tool for tests of behavior, not of load.
- **For unit tests without a network,** give the client a function: `new Client("https://shop.test", { transport: () => ({ status: 200, body: "{}" }) })`.

## Working on it

```shell
cd typescript
npm ci
npm run check && npm test
```

The tests need `openssl` to make a certificate. [`spec/`](https://github.com/o0lp/fetchly/tree/main/spec) has the cases that Fetchly must pass in every language. Read it before you change how a request is built or what a report says.
