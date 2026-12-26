# Changelog

## 1.1.0 (unreleased)

Everything here is additive. Code written or compiled against 1.0.0 keeps working.

- Upload files as `multipart/form-data` with `ServiceRequest.Files` and `ServiceRequestFile`.
- Fill `{name}` route placeholders with escaped values through `ServiceRequest.PathParams`.
- Limit a single execution with `ServiceRequest.Timeout`; expiry has an inner `TimeoutException`.
- Add the opt-in `Fetchly.Extensions` namespace: chainable request helpers, bearer and
  basic authentication, `ReadJson`, `ReadBytes`, `GetHeader`, `EnsureSuccess`, and
  `ToDiagnosticString` with sensitive values redacted by name.
- Fix routes whose first segment contains a colon, such as `items:search`, losing `BaseUrl`.
- Fix a `NullReferenceException` on .NET Framework when a custom handler returns no content.
- Validate packages against the published 1.0.0 API and an already-compiled 1.0.0 caller.
- Add recipes, a security policy, contributor and agent guides, and issue templates.

## 1.0.0

- Preserve the 0.2.0 API and request, response, and ownership behavior.
- Validate the packed API against the published 0.2.0 package and exercise
  installed-package consumers, including both Standard assets on .NET 8.
- .NET Framework 4.6.1 is unsupported; dependencies warn for that target.
  A Framework 4.8-targeted smoke test ran on 4.8.1; Mono remains unverified.

## 0.2.0

- Add request-only `ExecuteAsync()` and `ExecuteAsync<T>()` extensions with a
  long-lived default transport and cancellation support.
- Support synchronous `Execute()` / `Execute<T>()` with shared, configured, or
  explicit clients, plus `FetchlyClient.Send()` for low-level messages.
- Allow a caller-owned `ServiceRequest.Client` for configured clients without
  passing the client at every execution; explicit-client execution still wins.
- Disable automatic cookies on the shared transport to avoid cross-test cookie
  leakage; rotate pooled connections after two minutes on .NET 8+.
- Expand the README and add guides for requests, responses, clients, and testing.
- Preserve the 0.1.0 explicit-client APIs and behavior.

## 0.1.0

- Initial HTTP execution, buffered response inspection and JSON deserialization.
- Add reusable service requests with query and body parameters, typed or raw
  responses, response metadata, cancellation, and explicit client ownership.
