# Responses, errors, and diagnostics

[Guide index](index.md)

## Raw and typed service responses

```csharp
using var raw = await request.ExecuteAsync();
var body = raw.Content; // includes HTTP error and non-JSON bodies
var status = raw.HttpStatusCode;
var data = raw.ReadData<Item>(); // applies service-response rules below
```

```csharp
using var result = await request.ExecuteAsync<Item>();
var status = result.Response.HttpStatusCode;
var item = result.Data;
```

`ServiceResult<T>` combines a `ServiceResponse` and `Data`; disposing the result
disposes that response. Both own the generated request message and response
message, but neither owns the executing client.

Synchronous `Execute()` / `Execute<T>()` return the same types with the same
metadata, JSON, exception, and disposal rules. `FetchlyClient.Send()` is the
synchronous equivalent of `SendAsync()` for low-level messages.

| ServiceResponse member | Meaning |
| --- | --- |
| `HttpStatusCode`, `IsSuccessStatusCode` | Actual HTTP result, including 4xx/5xx. |
| `Content` | Buffered, decoded body, including error text. |
| `FinalUri` | Handler-provided final request URI, including redirects when available. |
| `ExecutionTime` | Time through dispatch, body buffering, and string decoding; not JSON model parsing. |
| `Headers` | Response headers; content headers are on the underlying message. |
| `SentBody` | Original JSON/raw or URL-encoded form body; null when absent or for a file upload. |
| `RawResponse` | The underlying `FetchlyResponse`. |

Use `response.RawResponse.Message.Content.Headers` for content headers.
Metadata depends on the handler; a custom handler may leave `FinalUri` null.
`SentBody` describes the generated original body, not a capture of bytes after
arbitrary custom handler transformations.

## Typed JSON rules

`ExecuteAsync<T>()` and `ServiceResponse.ReadData<T>()` use these rules:

| Response | Data behavior |
| --- | --- |
| 2xx or 409, eligible nonempty JSON | Deserialize to `T`. |
| Other HTTP statuses | `default(T)`, preserving raw content/status. |
| Empty/whitespace body | `default(T)`. |
| `text/html`, `text/plain`, or `application/pdf` | `default(T)`, even on 2xx/409. |
| Eligible body containing malformed/incompatible JSON | JSON exception propagates. |
| Eligible body containing JSON `null` | Deserializer's null/default behavior for `T`. |

Media-type exclusions are case-insensitive. This is not a complete MIME allowlist:
other types, including a missing Content-Type, attempt JSON deserialization when
status and body qualify. Choose raw execution for arbitrary binary/download content;
the library buffers and decodes bodies as strings, not streaming binary files.
Use `ReadBytes()` from `Fetchly.Extensions` for the undecoded body.

Default service-response JSON options match property names case-insensitively.
`ServiceRequest.JsonOptions` replaces those defaults for typed execution.
For `ReadData<T>(options)`, supply options explicitly. Request options affect body
serialization too. Invalid JSON is never silently converted into null data.

For value types, default data can be zero or false. Do not infer success solely
from data's value. Check status and the API's payload contract.

## Envelopes and untyped data

```csharp
using var result = await request.ExecuteAsync<System.Text.Json.JsonElement>();
if (result.Response.IsSuccessStatusCode &&
    result.Data.ValueKind == System.Text.Json.JsonValueKind.Object)
{
    var name = result.Data.GetProperty("data").GetProperty("name").GetString();
}
```

Alternatively model the service's envelope in your application and call
`ExecuteAsync<Envelope<Item>>()`. Fetchly does not supply company-specific wrapper
DTOs. `dynamic` does not provide a Newtonsoft-style dynamic JSON object; prefer
`JsonElement` or an explicit DTO.

## Optional response helpers

Import `Fetchly.Extensions` for these methods on `ServiceResponse`:

| Method | Behavior |
| --- | --- |
| `ReadJson<T>(options)` | Deserializes whatever the status or media type; case-insensitive by default. Empty or malformed bodies throw `JsonException`. |
| `ReadBytes()` | Copy of the undecoded buffered body. |
| `GetHeader(name)` | Response or content header, values joined with a comma and space, or null. |
| `EnsureSuccess()` | Returns the response on 2xx, otherwise throws `HttpRequestException` with method, redacted URL and status. |
| `ToDiagnosticString(includeBodies)` | Request and response summary with headers. Bodies are off by default and cut at 4096 characters. |
| `EnsureSuccessWithReport()` | Like `EnsureSuccess`, with a [bug report](bug-reports.md) in the message. |
| `ToBugReport(expected)` | A paste-ready report with both bodies, in which sensitive values are masked by name. |
| `ToCurl()` | A command that sends the same request from a Unix shell. |

`EnsureSuccess` does not dispose the response, so keep it in a `using` declaration.
Redaction matches header and query **names** such as `Authorization`, `Cookie`,
`X-Api-Key`, `access_token`, and `sig`. User information and fragments are dropped
from URLs. URL paths and values under other names are not redacted. `ToDiagnosticString` does not redact
bodies; the bug report masks JSON properties and form fields by name.

## Low-level response differences

`FetchlyClient.SendAsync(message)` returns `FetchlyResponse`, exposing `Message`,
`StatusCode`, `IsSuccessStatusCode`, `Content`, `Headers`, `FinalUri`, and `Elapsed`.
`ReadJson<T>(options)` parses regardless of status or media type, with ordinary
System.Text.Json defaults unless options are provided. Empty content throws.
This intentionally differs from the service-response filtering above.

The caller still owns the original `HttpRequestMessage`; disposing this low-level
response disposes only its response message, not the request or client.

## Exceptions and diagnostics

HTTP 4xx/5xx are returned, not automatically thrown. Network/TLS failures,
cancel/timeout exceptions, response-buffer limits, content decoding failures,
invalid request configuration, and JSON parsing errors propagate to the test.
On execution/parsing failure, Fetchly disposes generated messages/responses as
appropriate before rethrowing. It does not retry, swallow exceptions, or
return a success-shaped fallback.

If a typed request fails to parse, use raw execution when reproducing against a
safe, repeatable endpoint to inspect the response first; do not blindly repeat
non-idempotent operations. Inspect media type and raw body before assuming a DTO
problem. Use a configured client's buffer limit to bound buffered response bytes.

Fetchly logs nothing automatically, and only the diagnostics in `Fetchly.Extensions` and `Fetchly.Diagnostics` redact. Bodies, sent
payloads, headers, cookies, and URLs may contain credentials or personal data.
Redact application-owned diagnostics before logging or attaching them to reports.
