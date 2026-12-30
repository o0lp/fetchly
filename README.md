# Fetchly

![Fetchly](https://raw.githubusercontent.com/o0lp/fetchly/main/icon.png)

[![CI](https://github.com/o0lp/fetchly/actions/workflows/ci.yml/badge.svg)](https://github.com/o0lp/fetchly/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Fetchly.svg)](https://www.nuget.org/packages/Fetchly)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/o0lp/fetchly/blob/main/LICENSE)
[![Sponsor](https://img.shields.io/badge/sponsor-GitHub%20Sponsors-ea4aaa?logo=githubsponsors&logoColor=white)](https://github.com/sponsors/o0lp)
[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20Me%20a%20Coffee-support-FFDD00?logo=buymeacoffee&logoColor=black)](https://buymeacoffee.com/greggismonb)

HTTP request and response helpers for .NET API tests. Start with a `ServiceRequest`,
execute it synchronously or asynchronously, and inspect the status, body, timing,
headers, and optional typed data.
Fetchly handles HTTP execution, not assertions or test-framework lifecycle.

Also for [Python](https://github.com/o0lp/fetchly/tree/main/python) (`pip install o0lp-fetchly`) and
[TypeScript](https://github.com/o0lp/fetchly/tree/main/typescript) (`npm install --save-dev @o0lp/fetchly`),
with the same rules and the same bug report. This page is about .NET.

> **Support Fetchly.** Help fund maintenance and new API-testing features with a
> [GitHub Sponsors subscription](https://github.com/sponsors/o0lp) or a one-off
> [Buy Me a Coffee](https://buymeacoffee.com/greggismonb) contribution.

```csharp
using Fetchly;

var request = new ServiceRequest
{
    BaseUrl = "https://example.test/api/",
    Route = "items/42"
};
using var response = await request.ExecuteAsync();
Console.WriteLine($"{response.HttpStatusCode}: {response.Content}");
```

No client setup is required for an absolute URL. The execution extensions manage
a shared, long-lived HTTP transport, not a new `HttpClient` per call. For
authentication, relative routes, cookies, custom handlers, or transport settings,
provide a configured client without changing the request-building workflow.

## Failures you can paste into a bug report

`response.ToBugReport("201 Created")` turns a failed call into a finished bug report: a title,
a `curl` command that repeats the request, what you expected, what came back, and both bodies.
Copy it from the build log into Jira, Azure Boards, or a GitHub issue. There is nothing to edit.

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

Tokens, passwords, cookies, and API keys are masked by name, in headers, addresses, and bodies.
[How to use it](https://github.com/o0lp/fetchly/blob/main/docs/bug-reports.md), and how to get it without
a line of code from [Softly.Automation](https://automation-framework.o0lp.com).

## Installation and platforms

```powershell
dotnet add package Fetchly
```

| Package | Purpose |
| --- | --- |
| `Fetchly` | Request construction, HTTP execution, buffered response inspection, and JSON deserialization. |

Targets .NET Standard 2.0, .NET Standard 2.1, and .NET 8, 9, 10, and 11. The
Standard assets use the `System.Text.Json` package; modern .NET assets have no
package dependencies. There are no ServiceStack dependencies and no required
assertion library, dependency-injection container, or test framework.

As of December 2026, .NET 8 and 9 are out of Microsoft support; .NET 10 and 11
remain supported. See the [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
for current dates. These target assets do not extend the runtime's support period.
.NET Standard 2.0 is intended for compatible .NET Framework and Mono hosts.
An installed-package smoke test targeting .NET Framework 4.8 has run on a 4.8.1
runtime; Mono and other Framework runtimes have not been verified.
**.NET Framework 4.6.1 is not supported.** NuGet may still select the Standard
2.0 asset for a 4.6.1-targeted application, but `System.Text.Json` 10 and its
transitive dependencies report that target as unsupported. These warnings are
not suppressed. Microsoft recommends .NET Framework 4.7.2 or higher for
[.NET Standard libraries](https://learn.microsoft.com/en-us/dotnet/standard/net-standard).
Examples use modern C# syntax; adapt object/collection initializers for older
compilers. Network tests require an accessible HTTP(S) service.

## Documentation

The [documentation guide](https://github.com/o0lp/fetchly/blob/main/docs/index.md)
expands this quick start, and [fetchly.o0lp.com](https://fetchly.o0lp.com) has it as a website:

- [Getting started](https://github.com/o0lp/fetchly/blob/main/docs/getting-started.md): first request and a complete MSTest example.
- [Building requests](https://github.com/o0lp/fetchly/blob/main/docs/requests.md): URLs, parameters, headers, JSON, and forms.
- [Clients and ownership](https://github.com/o0lp/fetchly/blob/main/docs/clients.md): shared defaults, custom clients, cancellation, and parallel tests.
- [Recipes](https://github.com/o0lp/fetchly/blob/main/docs/recipes.md): authentication, uploads, setup calls, polling, and failure reports.
- [Bug reports](https://github.com/o0lp/fetchly/blob/main/docs/bug-reports.md): paste-ready failures, curl commands, and recording every request of a test.
- [Responses and errors](https://github.com/o0lp/fetchly/blob/main/docs/responses.md): typed data, disposal, exceptions, and diagnostics.
- [API reference and migration](https://github.com/o0lp/fetchly/blob/main/docs/api-reference.md): public entry points and migration decisions.

## Why Fetchly

| Need | Fetchly |
| --- | --- |
| Start from a request, not HTTP plumbing | `new ServiceRequest { ... }` and `ExecuteAsync()`. |
| Keep full control of HTTP behavior | Optional caller-owned `HttpClient` through `FetchlyClient`. |
| Inspect API errors as test results | HTTP 4xx/5xx remain responses, not automatically thrown exceptions. |
| Inspect the actual sent body and final URL | `SentBody` and `FinalUri` on service responses. |
| Upload files and fill route templates | `Files` and `PathParams`, with escaping handled for you. |
| Paste a failure into a bug tracker as it is | `ToBugReport()` has the request, the response, and a `curl` command, with secrets masked. |
| Report a failure without leaking tokens | `ToDiagnosticString()` redacts sensitive headers and query values by name. |
| Use existing .NET messages | `FetchlyClient.SendAsync(HttpRequestMessage, ...)`. |
| Keep tests framework-independent | Use Softly, another assertion library, or your framework's assertions. |

Fetchly does not generate endpoint clients, discover routes from DTOs, retry
requests, assert responses, or automatically log potentially sensitive payloads.

## Quick start

### Request-only execution

Import `Fetchly` to bring the execution extensions into scope. Supply `BaseUrl`
and `Route`, or put an absolute URL directly in `Route`.

```csharp
using Fetchly;

var request = new ServiceRequest
{
    BaseUrl = "https://example.test/api/",
    Route = "items",
    Method = HttpMethod.Post,
    DataObject = new { Name = "example" }
};
request.QueryParams["page"] = "1";
request.Headers["X-Test"] = "request-only";

using var result = await request.ExecuteAsync<Item>(cancellationToken);
var status = result.Response.HttpStatusCode;
var sentJson = result.Response.SentBody;
Item? item = result.Data;

public sealed class Item
{
    public string? Name { get; set; }
}
```

Use `ExecuteAsync()` for a raw `ServiceResponse`, or `ExecuteAsync<T>()` for a
`ServiceResult<T>` containing `Response` and optional `Data`. Dispose the
response/result with `using`; this does not dispose the HTTP client.

### Synchronous execution

The same request can be executed in synchronous tests without `await`:

```csharp
var request = new ServiceRequest { Route = "https://example.test/api/items/42" };
using var response = request.Execute();
// Or, when typed data is needed:
using var result = request.Execute<Item>(cancellationToken);
```

`Execute` / `Execute<T>` support the same shared, configured, and explicit clients,
cancellation, response ownership, and JSON rules as their async counterparts.
The low-level client similarly provides `Send` and `SendAsync`. Synchronous methods
block on the async pipeline and propagate original exceptions, not
`AggregateException` wrappers. Prefer async methods in async tests, UI contexts,
and high-concurrency code; sync calls occupy a thread while waiting. Custom
handlers used synchronously must not require the blocked caller's synchronization
context to complete.

### Configured client, same request workflow

Configure and retain the HTTP client for the lifetime of your fixture or service.
Assign `Client` when building a request if you do not want to pass it at execution.

```csharp
using System.Net.Http.Headers;
using Fetchly;

using var http = new HttpClient
{
    BaseAddress = new Uri("https://example.test/api/"),
    Timeout = TimeSpan.FromSeconds(30),
    MaxResponseContentBufferSize = 1024 * 1024
};
http.DefaultRequestHeaders.Authorization =
    new AuthenticationHeaderValue("Bearer", token);
var client = new FetchlyClient(http);

var request = new ServiceRequest { Client = client, Route = "items/42" };
using var result = await request.ExecuteAsync<Item>(cancellationToken);
```

`Client` is caller-owned. The original APIs also remain available:
`request.ExecuteAsync(client, cancellationToken)` and
`request.ExecuteAsync<Item>(client, cancellationToken)`. An explicit client
argument takes precedence over `request.Client`. Passing an explicit null client
still throws; it does not select the default transport.

There is no mutable global client configuration. Set headers on each request
for test-specific authorization; do not mutate a shared client's default headers
while other tests are executing.

### Assertions with Softly

Softly is optional and installed separately:

```powershell
dotnet add package Softly
```

```csharp
using Fetchly;
using Softly.Extensions;
using Softly.Logging;

using var scope = TestLogs.BeginScope();
var request = new ServiceRequest { Route = "https://example.test/health" };
using var response = await request.ExecuteAsync();

response.HttpStatusCode.IsOk("health status");
response.Content.ContainsText("ready", "health body");
scope.Log.ThrowIfFailed();
```

Create a scope for each test, not a shared static scope, and check its log before
the test finishes. See the [MSTest example](https://github.com/o0lp/fetchly/blob/main/docs/getting-started.md)
or use the Softly test-framework adapter appropriate to your project.

## Building requests

### URLs and query strings

```csharp
var request = new ServiceRequest
{
    BaseUrl = "https://example.test/api/",
    Route = "/items?existing=1"
};
request.QueryParams["search"] = "a&b";
request.AddParameters([
    new ServiceParameter
    {
        Name = "tag",
        Value = "x y",
        Type = ServiceParameterType.QueryString
    }
]);
// https://example.test/api/items?existing=1&search=a%26b&tag=x%20y
using var response = await request.ExecuteAsync();
```

An absolute HTTP(S) `Route` wins over `BaseUrl`. Otherwise a route is appended
to the base URL's path; leading route slashes do not discard that path.
With no `BaseUrl`, relative routes use a configured `HttpClient.BaseAddress`
and standard .NET URI resolution. The shared default client has no base address.
Query names and values are escaped; null query values become empty values.
Do not pre-encode them. Use additional parameters for repeated query keys.

### JSON bodies

```csharp
var request = new ServiceRequest
{
    Route = "https://example.test/items",
    Method = HttpMethod.Put,
    DataObject = new { Name = "sample" },
    JsonOptions = new System.Text.Json.JsonSerializerOptions
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
    }
};
using var result = await request.ExecuteAsync<Item>();
```

Body precedence is `Json`, then the last `RequestBody` parameter, then
`DataObject`. A string `DataObject` is sent verbatim rather than JSON-quoted.
Other objects are serialized with `System.Text.Json`. `JsonOptions` also controls
typed response deserialization; without it, response property matching is
case-insensitive. The default method is GET even when a body is present:
always select the API's intended method.

### Forms and headers

```csharp
var request = new ServiceRequest
{
    Route = "https://example.test/forms",
    Method = HttpMethod.Post
};
request.FormParameters["name"] = "a&b z";
request.Headers["Accept"] = "application/json";
using var response = await request.ExecuteAsync();
```

Forms use `application/x-www-form-urlencoded`, and cannot be combined with a JSON
or raw body. Headers are applied to the request or its content as appropriate;
`Content-Type` can override the default body's media type. A header that cannot
be applied throws rather than being ignored. There is no automatic method override
or implicit DTO route lookup.

### Path parameters, files, and timeouts

```csharp
var request = new ServiceRequest
{
    BaseUrl = "https://example.test/api/",
    Route = "users/{id}/documents",
    Method = HttpMethod.Post,
    Timeout = TimeSpan.FromSeconds(10)
};
request.PathParams["id"] = "a/b"; // sent as a%2Fb
request.FormParameters["title"] = "Report";
request.Files.Add(new ServiceRequestFile("file", "report.pdf", pdfBytes, "application/pdf"));
using var response = await request.ExecuteAsync();
```

Any file makes the request `multipart/form-data`. An expired `Timeout` throws
`TaskCanceledException` with an inner `TimeoutException`, so it can be told apart
from cancellation by the caller. These properties require Fetchly 1.1.

### Optional chainable helpers

Import `Fetchly.Extensions` to opt in to shorter setup and response helpers:

```csharp
using Fetchly;
using Fetchly.Extensions;

using var response = await new ServiceRequest { Route = "https://example.test/users/{id}" }
    .WithPathParam("id", "42")
    .WithBearerToken(token)
    .WithTimeout(TimeSpan.FromSeconds(10))
    .ExecuteAsync();

response.EnsureSuccess(); // throws HttpRequestException on non-2xx
Console.WriteLine(response.ToDiagnosticString());
```

They live in a separate namespace so upgrading cannot conflict with extension
methods you already wrote. See the [recipes](https://github.com/o0lp/fetchly/blob/main/docs/recipes.md).

## Responses and failure behavior

| Execution | Result | JSON behavior |
| --- | --- | --- |
| `request.ExecuteAsync()` | `ServiceResponse` | No automatic deserialization. |
| `request.ExecuteAsync<T>()` | `ServiceResult<T>` | Reads eligible nonempty bodies on 2xx or 409. |
| `client.SendAsync(message)` | `FetchlyResponse` | Call `ReadJson<T>()` explicitly on any status. |

`Execute()`, `Execute<T>()`, and `Send(message)` return the same response types
synchronously, with the same status and JSON behavior.

Service responses expose `HttpStatusCode`, `IsSuccessStatusCode`, decoded
`Content`, `FinalUri`, `ExecutionTime`, response `Headers`, and `SentBody`.
`RawResponse.Message` gives access to the underlying message and content headers.
The response body is buffered before execution returns; this is not a streaming API.

Typed service execution returns default data for other HTTP errors, empty bodies,
or `text/html`, `text/plain`, and `application/pdf` media types. Malformed eligible
JSON throws `JsonException`. With default converters, JSON `null` produces null data
for reference and nullable value types, throws `JsonException` for non-nullable value
types such as `int`, and yields a `JsonElement` with `ValueKind.Null` for `JsonElement`.
When deserialization is skipped, value-type data may be `0`, `false`, or another
default value; always inspect the status too.
Use your own envelope DTO or `JsonElement` for nested/untyped response data.

HTTP 4xx/5xx do not automatically throw. Transport failures, cancellation,
timeouts, response size limits, decoding errors, invalid request configuration,
and JSON errors propagate. Fetchly does not swallow failures, retry writes, or
turn them into success-shaped responses.

## Client lifetime and parallel tests

The request-only default owns one lazily created HTTP client for the process.
Automatic cookies are disabled so a server's `Set-Cookie` cannot leak into another
test. .NET 8+ recycles pooled connections after two minutes to refresh DNS on new
connections. Standard assets use `HttpClientHandler`; they do not configure an
equivalent connection lifetime. Defaults otherwise follow .NET (including the
100-second timeout, platform proxy/TLS behavior, redirects, and buffering limit).
Provide your own client when those defaults do not meet your needs.

Fetchly never disposes a caller-supplied client. Configure authentication, handler
chains, cookie containers, redirects, TLS policy, timeout, proxy, and buffer size
before sending. Keep certificate validation enabled. `IHttpClientFactory` clients
can be wrapped in `FetchlyClient`; their lifetime remains the application's concern.

Each execution builds a fresh message, so a `ServiceRequest` can be reused
sequentially. Do not mutate it or its dictionaries/options during execution.
Prefer independent requests per parallel test and independent handlers for tests
that need separate cookie or authentication state.

## Low-level .NET messages

```csharp
using var http = new HttpClient(); // retain across requests in real fixtures
var client = new FetchlyClient(http);
using var message = new HttpRequestMessage(HttpMethod.Get, "https://example.test/items");
using var response = await client.SendAsync(message, cancellationToken);
var data = response.ReadJson<Item>();
```

For this low-level path, the caller owns the client and request message, as well
as the returned response. `ReadJson<T>()` deserializes regardless of status or
media type, and throws for an empty or malformed JSON body.

## Diagnostics and sensitive data

Fetchly performs no automatic logging or redaction. `ToDiagnosticString()` in
`Fetchly.Extensions` builds a report on request: it redacts headers and query values
with sensitive-looking names and leaves bodies out unless you ask for them. Redaction
is by name, so review what your service puts elsewhere. Avoid logging authorization,
cookies, raw bodies, or URLs containing tokens or personal data. `Content` and
`SentBody` are raw decoded payloads. Application-owned loggers must redact them
before writing or attaching them to test reports. `FinalUri` reflects the final
request URI when supplied by the handler; it may differ after redirects.

## Development and packaging

```powershell
dotnet restore Fetchly.slnx
dotnet format Fetchly.slnx --verify-no-changes --no-restore
dotnet build Fetchly.slnx -c Release --no-restore
dotnet test Fetchly.slnx -c Release --no-build
dotnet test src/Fetchly.Tests -c Release -f net8.0 -p:FetchlyForceNetStandard=true -p:CollectCoverage=false
dotnet test src/Fetchly.Tests -c Release -f net8.0 -p:FetchlyForceNetStandard=true -p:FetchlyNetStandardTarget=netstandard2.1 -p:CollectCoverage=false
dotnet pack src/Fetchly/Fetchly.csproj -c Release -o artifacts
```

Commands assume the repository root and SDK/runtimes for all declared modern
targets. Tests use MSTest, method-level parallelism, per-test Softly scopes, and
Coverlet. CI requires line coverage strictly above 91% for each modern target;
there are no production coverage exclusions. Both Standard assets are exercised
on .NET 8, with a framework-attribute assertion confirming the selected asset.
Forced-Standard runs isolate test outputs and intermediate caches under
`bin/<configuration>/<selected-standard>/` and
`obj/<configuration>/<selected-standard>/`. This prevents an earlier asset with
the same file size and timestamp from being reused when switching targets.

For a local feed, add the absolute `artifacts` directory as a package source in
the consumer. The package version is set in `Directory.Build.props`.
Packing validates the package against the published 1.2.0 API baseline but does
not publish or release it. Run the package-consumer checks with
`pwsh tests/PackageConsumer/verify.ps1 -PackageDirectory artifacts`: these restore
the packed package, exercise both Standard assets on .NET 8, and run a consumer
compiled against each published version with the new assembly.
On Windows, `pwsh tests/FrameworkConsumer/verify.ps1 -PackageDirectory artifacts`
tests a .NET Framework 4.8-targeted installed-package consumer on the installed
Framework runtime. Add `-Framework net461` to reproduce the dependency warnings;
check the printed runtime release before interpreting the result.
The tag-triggered publishing workflow requires separately configured NuGet trusted
publishing, the `NUGET_USER` repository variable, and the `nuget` environment.

## Support, versioning and sponsorship

Fetchly is MIT licensed. Report reproducible problems or feature requests through
[GitHub issues](https://github.com/o0lp/fetchly/issues), omitting secrets and private
endpoints. Release changes are recorded in the
[changelog](https://github.com/o0lp/fetchly/blob/main/changelog.md).
Versioning follows SemVer. 1.2 only adds to the 1.1 API; existing code compiles and
runs unchanged. .NET Framework 4.6.1 is not supported; see the migration and
response guides for serializer and transport rules.
Report vulnerabilities through the [security policy](https://github.com/o0lp/fetchly/blob/main/SECURITY.md),
and see [contributing](https://github.com/o0lp/fetchly/blob/main/CONTRIBUTING.md) to propose a change.

To support ongoing development, [subscribe through GitHub Sponsors](https://github.com/sponsors/o0lp).
One-off support is welcome through [Buy Me a Coffee](https://buymeacoffee.com/greggismonb).
