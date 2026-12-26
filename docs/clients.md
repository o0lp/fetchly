# Clients, lifetime, and ownership

[Guide index](index.md)

## Request-only execution

```csharp
var request = new ServiceRequest { Route = "https://example.test/health" };
using var response = await request.ExecuteAsync(cancellationToken);
```

Extensions in the `Fetchly` namespace select `request.Client`, or lazily create a
shared default `FetchlyClient` if that property is null. The default transport is
retained for the process lifetime, not constructed/disposed per request.
It is not exposed for mutation and there is no global setter that one test could
change underneath another.

| Default | Behavior |
| --- | --- |
| Base address | None; use an absolute HTTP(S) URL. |
| Cookies | Automatic storage/replay disabled (`UseCookies = false`). |
| Connection lifetime on .NET 8+ assets | `SocketsHttpHandler.PooledConnectionLifetime = 2 minutes`. |
| Connection lifetime on Standard assets | Platform `HttpClientHandler` defaults; no explicit DNS rotation. |
| Timeout | .NET's default 100 seconds. |
| Buffering | .NET's default `MaxResponseContentBufferSize`; responses are fully buffered. |
| Redirects, proxy, TLS | Platform handler defaults, including certificate validation. |
| Retries and automatic logging | None. |

Cookie isolation means a response's `Set-Cookie` will not authenticate a subsequent
default request. For session tests, create a dedicated configured cookie container
and client. Connection recycling refreshes DNS when new connections are made;
it does not interrupt an active request after two minutes. Standard consumers
needing deterministic DNS refresh should manage client/handler lifetime themselves.

## Caller-configured clients

```csharp
using var handler = new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseCookies = true,
    CookieContainer = new System.Net.CookieContainer()
};
using var http = new HttpClient(handler)
{
    BaseAddress = new Uri("https://example.test/api/"),
    Timeout = TimeSpan.FromSeconds(20),
    MaxResponseContentBufferSize = 1024 * 1024
};
var client = new FetchlyClient(http);
var request = new ServiceRequest { Client = client, Route = "items" };
using var result = await request.ExecuteAsync<Item>(cancellationToken);
```

Configure handlers, headers, credentials, proxy, timeout, and response size limits
before sending. Fetchly uses the supplied `HttpClient` without replacing its
settings or taking ownership. Retain the client across requests and dispose it
at the fixture/service boundary. When constructing `HttpClient(handler)`, the
client owns the handler by default; `disposeHandler: false` is a .NET option when
your application manages the handler separately.

Do not disable certificate validation to make a test pass. Configure a trusted
test certificate or repair the test environment.

Factory-created clients work too:

```csharp
var client = new FetchlyClient(httpClientFactory.CreateClient("test-api"));
var request = new ServiceRequest { Client = client, Route = "items" };
using var response = await request.ExecuteAsync();
```

Fetchly does not register DI services or create named clients; the application
manages the factory and its client lifetime.

## Selection and compatibility

| Call | Client used |
| --- | --- |
| `request.ExecuteAsync()` / `ExecuteAsync<T>()` | `request.Client`, otherwise shared default. |
| `request.ExecuteAsync(cancellationToken)` / typed equivalent | Same selection; token forwarded. |
| `request.ExecuteAsync(client, cancellationToken)` / typed equivalent | Explicit argument, even when `request.Client` is set. |

The original explicit-client signatures remain unchanged. An explicit null
argument throws `ArgumentNullException`, preserving the old contract instead
of falling back to the default. The new methods are extensions rather than
replacement instance methods; `using Fetchly` brings them into scope.
For unambiguous calls with a default literal token, use
`cancellationToken: default` (a positional `default` can bind to the old client
argument). Prefer named arguments when intent would otherwise be unclear.

## Cancellation and errors

```csharp
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
using var response = await request.ExecuteAsync(timeout.Token);
```

The token flows through the existing pipeline to `HttpClient.SendAsync`, which
buffers response content. Modern .NET also passes it to decoded string reading;
Standard uses the parameterless string-read API after cancellable buffering.
For a limit on one request, set `ServiceRequest.Timeout` instead; its expiry carries an
inner `TimeoutException`. Cancellation/timeout exceptions propagate. A canceled operation does not dispose
the configured or shared client; subsequent requests can still use it.

## Synchronous and asynchronous execution

Every execution path has both forms:

| Synchronous | Asynchronous |
| --- | --- |
| `request.Execute(token)` | `await request.ExecuteAsync(token)` |
| `request.Execute<T>(token)` | `await request.ExecuteAsync<T>(token)` |
| `request.Execute(client, token)` | `await request.ExecuteAsync(client, token)` |
| `request.Execute<T>(client, token)` | `await request.ExecuteAsync<T>(client, token)` |
| `client.Send(message, token)` | `await client.SendAsync(message, token)` |

Tokens may be omitted. Synchronous service methods are extensions in `Fetchly`.
Their client selection, buffering, typed-data filtering, disposal, and cancellation
are identical to asynchronous execution. An explicit null client is still an error.

Synchronous methods use `GetAwaiter().GetResult()` on the existing asynchronous
pipeline, allowing async-only handlers and Standard targets to use the same path.
They propagate the original exceptions instead of wrapping them in
`AggregateException`. They are blocking APIs, not a separate synchronous HTTP
transport or a performance optimization.

Fetchly's internal awaits do not capture the caller's synchronization context.
Custom handlers may do so, however: a handler that needs a blocked UI/test context
can deadlock during synchronous execution. Prefer async methods in async tests,
UI contexts, and highly concurrent code; use context-independent custom handlers
when using the synchronous API. Cancellation still depends on the underlying
handler honoring its token.

## Disposal and parallel execution

| Object | Owner |
| --- | --- |
| Shared default client/handler | Fetchly, for process lifetime. |
| Configured `HttpClient`/handler | Caller (or its factory/lifetime policy). |
| `ServiceRequest` | Plain reusable description; not disposable. |
| `ServiceResponse` / `ServiceResult<T>` | Caller; disposal also disposes the generated request. |
| Low-level `HttpRequestMessage` passed to `SendAsync` | Caller, independently of response disposal. |

Parallel tests should use independent request objects and per-test assertion
scopes. Reuse an HTTP client only when its configuration is stable and its handler
supports concurrent calls. Do not concurrently change default headers or share
cookie/authentication state between tests that require isolation. Use per-request
headers for tokens that differ between tests, and caller-supplied handlers for
deterministic unit tests.
