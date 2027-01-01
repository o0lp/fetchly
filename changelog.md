# Changelog

## Unreleased

- Normalize percent-encoded unreserved characters in diagnostic URLs consistently across the language packages.

## 1.2.0 (2026-12-30)

Everything here is additive. Code written or compiled against 1.1.0 keeps working.

- Add `ToBugReport()`: a failed call as a finished bug report, with the expected and actual results,
  both bodies, and a `curl` command. It can be pasted into a bug tracker without editing.
- Add `EnsureSuccessWithReport()` for setup calls, and `ToCurl()`.
- Add `Fetchly.Diagnostics.ExchangeRecorder`, which gives a test each request that it sent, also one
  without a response. Nothing is recorded unless a test asks for it.
- Mask sensitive JSON properties and form fields by name in these reports, besides headers and query values.
  A list or an object under such a name is masked as a whole.
- Link the package to its website, <https://fetchly.o0lp.com>.

## 1.1.0 (2026-12-26)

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
