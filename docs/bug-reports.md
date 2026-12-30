# Bug reports

[Guide index](index.md)

Fetchly 1.2 writes a failed call as a bug report that can be pasted into Jira, Azure Boards, or a
GitHub issue without editing. Nothing is written unless a test asks for it.

```csharp
using Fetchly;
using Fetchly.Extensions;

using var response = await request.ExecuteAsync();
if (response.HttpStatusCode != HttpStatusCode.Created)
{
    Assert.Fail(response.ToBugReport("201 Created"));
}
```

````markdown
# POST https://shop.test/orders: 500 Internal Server Error

## Steps to reproduce

Send this request:

```shell
curl 'https://shop.test/orders' \
  -H 'Authorization: [REDACTED]' \
  -H 'Content-Type: application/json; charset=utf-8' \
  --data-raw '{"item":"chair","quantity":2}'
```

## Expected result

201 Created

## Actual result

500 Internal Server Error

```text
> POST https://shop.test/orders
> Authorization: [REDACTED]
> Content-Type: application/json; charset=utf-8

{"item":"chair","quantity":2}

< 500 Internal Server Error, after 84 ms
< Content-Type: application/json; charset=utf-8
< Content-Length: 20

{"error":"no stock"}
```

- **Sent:** 2026-12-30 14:03:11 UTC
````

## Choose a method

| Method | Use it for |
| --- | --- |
| `response.ToBugReport(expected)` | The whole report. Without an expected result, it says that a successful status was expected. |
| `response.EnsureSuccessWithReport()` | A setup call. It throws `HttpRequestException` with the report when the status isn't 2xx, and returns the response otherwise. |
| `response.ToCurl()` | Only the command that repeats the request, for a Unix shell. |
| `ExchangeRecorder.Start(callback)` | Every request of a test, also one that got no response. |

`EnsureSuccess()` and `ToDiagnosticString()` are as short as before.

## Record every request of a test

```csharp
using Fetchly.Diagnostics;

var exchanges = new List<HttpExchange>();
using (ExchangeRecorder.Start(exchanges.Add))
{
    // Everything that this test sends with Fetchly is recorded, on any client.
}
Console.WriteLine(exchanges[exchanges.Count - 1].ToBugReport());
```

- Tests that run in parallel don't see each other's requests.
- A timeout or a refused connection is recorded too, and the exception still reaches the test.
- When a test sends requests in parallel, the callback can run on several threads. Use a thread-safe collection then.
- `HttpExchange` has the method, address, status, time, and error. `ToString()` writes the exchange and `ToCurl()` the command.
- Requests that don't go through Fetchly are not recorded.
- For a message sent with `FetchlyClient.SendAsync`, the body is recorded when it is a `StringContent` or `FormUrlEncodedContent`.

[Softly.Automation](https://automation-framework.o0lp.com) 0.8 does this for each test, and puts the last
requests into the bug report of a failed test. No code is needed there.

## What is masked

Values are masked by **name**: headers such as `Authorization`, `Cookie`, and `X-Api-Key`, query values,
JSON properties, and form fields such as `password`, `access_token`, and `clientSecret`. A list or an object under such a
name is masked as a whole. User information in an
address is left out.

Not masked are URL paths, secrets under another name, and personal data. Masking is a safety net, so use test
accounts and look at a report before it leaves your team.

Replace `[REDACTED]` before you run a command. A body longer than 4096 characters is cut, and the command says so.
Only text bodies are written. For other types, the report has the size and the type.
