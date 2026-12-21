# Changelog

## 1.0.0-preview.1 (unreleased)

- Preserve the 0.2.0 API and request, response, and ownership behavior.
- Validate the packed API against the published 0.2.0 package and exercise
  installed-package consumers, including both Standard assets on .NET 8.
- Document runtime support status, a Framework 4.8-targeted smoke test on 4.8.1,
  and the unresolved .NET Framework 4.6.1 and Mono limitations.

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
