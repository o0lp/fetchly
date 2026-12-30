# Recipes

[Guide index](index.md)

These recipes need Fetchly 1.1 and both namespaces:

```csharp
using Fetchly;
using Fetchly.Extensions;
```

## Authenticate one request

```csharp
var request = new ServiceRequest { Route = "https://example.test/me" }.WithBearerToken(token);
// or .WithBasicAuth(userName, password)
```

Per-request credentials keep parallel tests with different users independent.

## Stop when a setup call fails

```csharp
using var created = await new ServiceRequest { Route = "https://example.test/users", Method = HttpMethod.Post }
    .WithJsonBody(new { Name = "sample" })
    .ExecuteAsync();
created.EnsureSuccess();
```

Leave `EnsureSuccess` out when the status is what the test is checking.

## Assert on an error payload

```csharp
using var response = await request.ExecuteAsync();
var problem = response.ReadJson<Problem>();
```

Typed execution skips most error bodies by design; `ReadJson` reads any status.

## Upload and download a file

```csharp
using var uploaded = await new ServiceRequest { Route = "https://example.test/files", Method = HttpMethod.Post }
    .WithFormField("title", "Report")
    .WithFile("file", "report.pdf", pdfBytes, "application/pdf")
    .ExecuteAsync();

using var downloaded = await new ServiceRequest { Route = "https://example.test/files/{id}" }
    .WithPathParam("id", "42")
    .ExecuteAsync();
var bytes = downloaded.ReadBytes();
var fileName = downloaded.GetHeader("Content-Disposition");
```

## Poll until a job finishes

Fetchly never retries. Combine it with the optional
[Waitr](https://github.com/o0lp/waitr) package when a test must wait for a result:

```csharp
using Waitr;

var job = await Wait.UntilValueAsync(
    async token =>
    {
        using var result = await new ServiceRequest { Route = "https://example.test/jobs/42" }.ExecuteAsync<Job>(token);
        result.Response.EnsureSuccess();
        return result.Data!;
    },
    value => value.State == "done",
    TimeSpan.FromSeconds(30),
    TimeSpan.FromMilliseconds(500),
    cancellationToken);
```

Poll only safe requests such as GET.

## Report a failed exchange

For a bug tracker, use `ToBugReport`. It has the request, the response, and a `curl` command:

```csharp
Assert.AreEqual(HttpStatusCode.Created, response.HttpStatusCode, response.ToBugReport("201 Created"));
```

See [Bug reports](bug-reports.md). For one short entry in a log, use `ToDiagnosticString`:

```csharp
if (!response.IsSuccessStatusCode)
{
    TestContext.WriteLine(response.ToDiagnosticString());
}
```

```text
POST https://example.test/login?code=[REDACTED] returned 401 Unauthorized in 12 ms
> Authorization: [REDACTED]
> Content-Type: application/json; charset=utf-8
< WWW-Authenticate: [REDACTED]
```

Pass `includeBodies: true` only when the payloads are safe to record. See
[what is and is not redacted](responses.md#optional-response-helpers).
