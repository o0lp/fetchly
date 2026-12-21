# Fetchly

Fetchly is a reusable HTTP execution library for API tests. It uses caller-owned
`HttpClient` instances, standard .NET request types, and no ServiceStack dependencies.
It targets .NET Standard 2.0 and 2.1 and .NET 8, 9, 10 and 11. The Standard
assets depend on System.Text.Json; modern .NET assets have no package dependencies.

```csharp
using System.Net;
using System.Net.Http.Headers;
using Fetchly;
using Softly.Extensions;
using Softly.Logging;

using var http = new HttpClient
{
    BaseAddress = new Uri("https://example.test/"),
    MaxResponseContentBufferSize = 1024 * 1024
};
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
var client = new FetchlyClient(http);
using var request = new HttpRequestMessage(HttpMethod.Get, "items?id=42");
using var response = await client.SendAsync(request, cancellationToken);
using var assertions = TestLogs.BeginScope();
((int)response.StatusCode).IsEqualTo((int)HttpStatusCode.OK, "status");
var item = response.ReadJson<Item>();
assertions.Log.ThrowIfFailed();
```

The caller owns the `HttpClient` and `HttpRequestMessage` and must dispose the
returned response. `Content` is a buffered decoded `string`; `Message` exposes
the original response, including content headers. Set
`HttpClient.MaxResponseContentBufferSize` before sending to bound the buffered
response bytes. HTTP error statuses are returned rather than thrown; transport,
cancellation, size-limit, decoding and JSON errors propagate. `ReadJson<T>()`
deserializes on any HTTP status and throws for an empty or malformed JSON body.
Avoid logging bodies, authorization headers or URLs containing secrets.

For JSON, set `request.Content` to a `StringContent` with the appropriate
media type. For forms use `FormUrlEncodedContent`. Encode query names and values
with `Uri.EscapeDataString` and construct the URI explicitly. Set redirects,
timeouts and certificates on the caller's HTTP client/handler. Fetchly does not
perform assertions; use Softly or another assertion library.

## Migration from the custom API helpers

This is a manual migration map, not a claim that the consuming application has
been migrated:

| Existing custom helper | Fetchly / .NET replacement |
| --- | --- |
| `CheckLinkUri` | Send a GET and check `IsSuccessStatusCode`. |
| `InitHttpClient` | Configure and retain an `HttpClient`; set `BaseAddress`, bearer authorization and handler explicitly. |
| `InitJsonApiClient`, `InitJsonServiceClient` | Configure `HttpClient` and create `FetchlyClient`; supply routes, serialization, timeout and headers explicitly. |
| `GetAsync`, `PostAsync`, `PatchAsync`, `PutAsync`, `DeleteAsync` | Create `HttpRequestMessage` with the corresponding method and call `SendAsync`. |
| `DeserializeResponseContent<T>` | `response.ReadJson<T>()`; unlike the old helper this is explicit and applies to any status, including 409. |
| `Execute<T>`, `Execute`, `RunService<T>` | `SendAsync`, inspect `Content`/`Message`/status/elapsed, then optionally call `ReadJson<T>()`. |
| `RunGenericResponseService` | Deserialize the application's own envelope DTO explicitly. |
| `AddParameters` | Construct the URI, headers, JSON or `FormUrlEncodedContent` explicitly. |
| `SetFeatureFlagOverrideHeader` | Serialize the application's flags and add its chosen header to the request. |
| `LogResponseDetails` | Application-owned logging; no automatic request/response logging is performed. |

ServiceStack request DTO routing, ServiceStack serializers, the old automatic
POST override for form/`UseHttpClient` requests, company-specific DTOs and
observed-call recording are not provided. Explicitly select the correct method
when migrating; redirects are controlled by the supplied handler. Result/null,
error-deserialization, URL construction and logging behavior differ from the
old helpers and require review at each call site.

## Development

`dotnet format Fetchly.slnx`, `dotnet format Fetchly.slnx --verify-no-changes`,
`dotnet build Fetchly.slnx -c Release`, and
`dotnet test Fetchly.slnx -c Release` run formatting, builds and the MSTest
suite with Softly assertions and Coverlet. To exercise the .NET Standard 2.0
asset, run `dotnet test src/Fetchly.Tests -c Release -f net8.0
-p:FetchlyForceNetStandard=true -p:CollectCoverage=false`.

For a local feed, run `dotnet pack src/Fetchly/Fetchly.csproj -c Release -o artifacts`
and add the absolute `artifacts` directory as a NuGet package source in the
consumer. The local package ID/version are `Fetchly`/`0.1.0`.

The tag-triggered release workflow requires separately configured NuGet trusted
publishing, the `NUGET_USER` repository variable and the `nuget` environment
with appropriate reviewers. These external settings are not established by
this repository. No release or package is published by a local pack.
