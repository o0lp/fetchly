# Getting started

[Guide index](index.md)

## Install

```powershell
dotnet add package Fetchly
```

Import `Fetchly`. No registration or client construction is needed for an absolute
HTTP(S) URL:

```csharp
using Fetchly;

var request = new ServiceRequest
{
    BaseUrl = "https://example.test/api/",
    Route = "items/42"
};
using var response = await request.ExecuteAsync();
Console.WriteLine(response.Content);
```

The placeholder domain does not serve this API. Substitute your test service
before running. `ExecuteAsync()` is an extension method in the `Fetchly`
namespace. A relative route alone needs a [configured client's base address](clients.md).

## Synchronous tests

```csharp
var request = new ServiceRequest { Route = "https://example.test/api/items/42" };
using var response = request.Execute();
using var result = request.Execute<Item>();
```

`Execute()` / `Execute<T>()` block until completion and accept a cancellation
token just like `ExecuteAsync()` / `ExecuteAsync<T>()`. They return the same
response/result types and preserve exceptions. Prefer async execution when the
test is already async; sync execution occupies the calling thread.
See [client guidance](clients.md#synchronous-and-asynchronous-execution) for
custom handler and synchronization-context considerations.

## A typed response

```csharp
var request = new ServiceRequest { Route = "https://example.test/api/items/42" };
using var result = await request.ExecuteAsync<Item>();
var name = result.Data?.Name;

public sealed class Item
{
    public string? Name { get; set; }
}
```

The service must return eligible nonempty JSON on success or HTTP 409 for typed
data. Check `result.Response.HttpStatusCode` independently of data; null data does
not mean success or failure by itself. See [response rules](responses.md).

## Complete MSTest example with Softly

In an existing MSTest project, add optional `Softly` alongside `Fetchly`:

```powershell
dotnet add package Softly
```

This example uses only the core Softly package, with an isolated assertion scope
per test. A failed assertion is recorded; `ThrowIfFailed()` fails the test after
the remaining assertions execute.

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using Fetchly;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

[TestClass]
public sealed class HealthTests
{
    [TestMethod]
    public async Task HealthEndpointIsReady()
    {
        using var scope = TestLogs.BeginScope();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var request = new ServiceRequest
        {
            Route = "https://example.test/health"
        };
        using var response = await request.ExecuteAsync(timeout.Token);

        response.HttpStatusCode.IsOk("health status");
        response.Content.ContainsText("ready", "health body");
        scope.Log.ThrowIfFailed();
    }
}
```

Replace the URL and expected body with the test service's contract. For automatic
setup/cleanup, use the appropriate Softly framework adapter instead of manually
managing scopes. Fetchly itself requires neither Softly nor MSTest and does not
perform assertions. Other frameworks can use exactly the same execution API.

## Next choices

Use request-only execution for simple absolute URLs. Supply `ServiceRequest.Client`
for a configured handler, fixture-level client, authentication, cookies, or buffer
limits. Existing `ExecuteAsync(client)` calls remain valid and take precedence over
the property. Build bodies and query strings with the [request guide](requests.md);
choose raw or typed results with the [response guide](responses.md).
