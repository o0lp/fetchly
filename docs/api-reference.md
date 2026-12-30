# API reference and migration

[Guide index](index.md)

Public members include XML documentation in the package for IntelliSense.
This map groups entry points by task; source links are repository-relative.

## Public surface map

| Type | Entry points and purpose |
| --- | --- |
| [ServiceRequest](../src/Fetchly/ServiceRequest.cs) | Mutable URL/method/body/header configuration, `PathParams`, `Files`, `Timeout`, optional `Client`, `AddParameters`, existing explicit-client `ExecuteAsync` and `ExecuteAsync<T>`. |
| [ServiceRequestExtensions](../src/Fetchly/ServiceRequestExtensions.cs) | Request-only `ExecuteAsync` / `ExecuteAsync<T>`, plus synchronous `Execute` / `Execute<T>` with request-only and explicit-client overloads. |
| [ServiceRequestFile](../src/Fetchly/ServiceRequestFile.cs) | Reusable in-memory file part for `ServiceRequest.Files`. |
| [ServiceRequestBuilderExtensions](../src/Fetchly/Extensions/ServiceRequestBuilderExtensions.cs) | Opt-in `Fetchly.Extensions`: `WithHeader`, `WithBearerToken`, `WithBasicAuth`, `WithQuery`, `WithPathParam`, `WithJsonBody`, `WithFormField`, `WithFile`, `WithTimeout`. |
| [ServiceResponseExtensions](../src/Fetchly/Extensions/ServiceResponseExtensions.cs) | Opt-in `Fetchly.Extensions`: `ReadJson<T>`, `ReadBytes`, `GetHeader`, `EnsureSuccess`, `EnsureSuccessWithReport`, `ToDiagnosticString`, `ToBugReport`, `ToCurl`. |
| [ExchangeRecorder](../src/Fetchly/Diagnostics/ExchangeRecorder.cs) | Opt-in `Fetchly.Diagnostics`: `Start(callback)` records each request of the current test. |
| [HttpExchange](../src/Fetchly/Diagnostics/HttpExchange.cs) | One masked request and response: `Method`, `Address`, `StatusCode`, `Outcome`, `Elapsed`, `Error`, `ToCurl`, `ToString`, `ToBugReport`. |
| [ServiceParameter](../src/Fetchly/ServiceParameter.cs) | Parameter `Name`, nullable `Value`, and `Type`; enum supports `QueryString` and `RequestBody`. |
| [ServiceResponse](../src/Fetchly/ServiceResponse.cs) | Raw metadata, `SentBody`, filtered `ReadData<T>`, and response/request disposal. |
| [ServiceResult&lt;T&gt;](../src/Fetchly/ServiceResult.cs) | Typed `Data` alongside `Response`; dispose once through the result. |
| [FetchlyClient](../src/Fetchly/FetchlyClient.cs) | Wraps caller-owned `HttpClient`; `Send` / `SendAsync(HttpRequestMessage, CancellationToken = default)`. |
| [FetchlyResponse](../src/Fetchly/FetchlyResponse.cs) | Buffered body, message, metadata, explicit unfiltered `ReadJson<T>`, and response disposal. |

## Choosing an execution path

```csharp
// Shared default transport, absolute URL required:
using var raw = await request.ExecuteAsync();
using var typed = await request.ExecuteAsync<Item>(cancellationToken);

// Configured transport without passing it at each execution:
request.Client = client;
using var configured = await request.ExecuteAsync<Item>();

// Original explicit-client APIs (override request.Client):
using var explicitRaw = await request.ExecuteAsync(client, cancellationToken);
using var explicitTyped = await request.ExecuteAsync<Item>(client, cancellationToken);
```

For synchronous tests, use `request.Execute()` / `Execute<Item>()` or the explicit
forms `Execute(client, cancellationToken)` / `Execute<Item>(client, cancellationToken)`.
For low-level synchronous execution, use `client.Send(message, cancellationToken)`.
These block on the asynchronous pipeline without wrapping original exceptions.
See [synchronous execution caveats](clients.md#synchronous-and-asynchronous-execution).

The 0.1.0 signatures, constructor, parameter names, and defaults remain unchanged:
`FetchlyClient(HttpClient client)`,
`FetchlyClient.SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)`,
`ServiceRequest.ExecuteAsync(FetchlyClient client, CancellationToken cancellationToken = default)`,
and its generic equivalent. Compiled consumers still bind to those methods;
new request-only extensions do not replace them. `Client` and the extensions are
additive surface. There is no new interface obligation or required DI registration.

Use `cancellationToken: default` rather than a positional `default` to select the
request-only token overload explicitly. `ExecuteAsync(null)` still selects the
old explicit-client method and throws; use `ExecuteAsync()` for shared defaults.

## Migrating custom helpers

This is a manual mapping, not a claim that any consuming application has migrated.
Review each service's error, null, serialization, route, and method semantics.

| Custom helper pattern | Fetchly / .NET replacement |
| --- | --- |
| Initialize client for every call | Request-only execution, or retain one configured `HttpClient` and wrap it in `FetchlyClient`. |
| Link check | Execute GET and inspect `IsSuccessStatusCode`. |
| Verb-specific GET/POST/PUT/PATCH/DELETE helpers | Set `ServiceRequest.Method`, or construct `HttpRequestMessage` for `SendAsync`. |
| Typed/untyped execute helpers | `ExecuteAsync<T>()` or raw `ExecuteAsync()`, optionally with an explicit client. |
| Service-specific JSON client/serializer | Standard `HttpClient` plus `System.Text.Json` options and explicit routes. |
| Generic envelope response helper | Application-owned envelope DTO or `JsonElement`. |
| Query and body parameter helpers | `QueryParams`, `AddParameters`, `Json`, `DataObject`, or `FormParameters`. |
| Header/feature-flag helper | Set the application's chosen headers on `request.Headers`. |
| Response logger / observed-call recorder | `ExchangeRecorder.Start`, with your own logging in the callback. None is automatic. |

The package does not provide ServiceStack DTO routing/serializers, legacy
`GetOrPost` parameter semantics, URL-segment/header parameter enum values,
company-specific DTOs, or automatic POST overrides. Forms preserve the selected
method. Header parameters must move to `Headers`, and path segments to `PathParams`.

Typed service execution reads only qualifying 2xx/409 bodies; low-level
`ReadJson<T>` is deliberately explicit and status-independent. Neither path masks
malformed eligible JSON. `System.Text.Json` converters and options may differ
from a previous serializer; verify dates, naming, enums, and null behavior with
representative models.

## Development checks

See [README development commands](../README.md#development-and-packaging).
The 1.2 release preserves the 1.1.0 signatures, named parameters, overloads,
and behavior. Package validation compares to the published 1.1.0 package; the
package consumer also exercises source calls and already-compiled 0.2.0, 1.0.0 and 1.1.0 callers.
New methods on existing types are extensions in `Fetchly.Extensions`, because adding them
to the types or the `Fetchly` namespace could change or break calls to a consumer's own
extension methods.
No application change is required to continue using its existing Fetchly client.
.NET Framework 4.6.1 is unsupported even though NuGet can select the Standard
2.0 asset. The Framework smoke test runs on the installed runtime and cannot
establish behavior on a different runtime version.
The test-project switch `FetchlyForceNetStandard=true` defaults to the 2.0 asset;
combine it with `FetchlyNetStandardTarget=netstandard2.1` for the 2.1 asset.
Both paths assert the actual loaded assembly's framework attribute.
Forced-Standard test runs use separate output and intermediate directories per
selected Standard asset, so switching between 2.0 and 2.1 does not reuse stale
copy-local assemblies or build caches.
Coverage is enforced for modern targets with no production exclusions.
Local packing creates `.nupkg` and symbol packages but never publishes them.
