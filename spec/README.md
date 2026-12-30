# What every language must do

Fetchly exists for more than one language. These files are the same for all of them, and the tests of each language run them, so a change that is missing somewhere fails a check.

| File | What it holds |
|---|---|
| [`addresses.json`](addresses.json) | The address that a base, a route, path parameters and query parameters give. `error` means that nothing may be sent. |
| [`bodies.json`](bodies.json) | What is sent for JSON, a form or a file, with its Content-Type. `body` is a finished text. |
| [`data.json`](data.json) | When a response holds the result, and when a test gets nothing instead |
| [`reports.json`](reports.json) | The bug report and the `curl` command, to the letter, with what has to be masked. `{time}` and `{date}` stand for the parts that change. |

Everything named `hidden` in `reports.json` is a secret, and must not be in the output.

## What each language has

| C# | Python | TypeScript | Java |
|---|---|---|---|
| `ServiceRequest`, `ExecuteAsync`, `Execute` | `Client`, `AsyncClient`, and `get`, `post` and the others for a single call | `Client`, and `get`, `post` and the others for a single call | `Client`, with `get`, `post` and the others. `new Client()` is for a single call. |
| `FetchlyClient` with an own `HttpClient` | `Client(transport=...)`. There is no `HttpClient` in Python, so Fetchly sends requests itself. | `new Client(url, { transport })`. Fetchly uses the HTTP client of Node.js, which knows proxies and certificates. | `it.transport(...)`. Fetchly uses the HTTP client of Java, which knows proxies and certificates, but not the text that a server sends beside the status. |
| `ReadJson<T>`, `ReadData<T>` | `json()`, `data()`, without types | `json<T>()`, `data<T>()`. The type is not checked. | `json(type)`, `data(type)`, with the Jackson or Gson of the project |
| `EnsureSuccess`, `EnsureSuccessWithReport` | `ensure_success()`, always with the report | `ensureSuccess()`, always with the report | `ensureSuccess()`, always with the report |
| `ToBugReport`, `ToCurl` | `to_bug_report()`, `to_curl()` | `toBugReport()`, `toCurl()` | `toBugReport()`, `toCurl()` |
| `ToDiagnosticString` | `str(response.exchange)`, with both bodies | `String(response.exchange)`, with both bodies | `response.exchange().toString()`, with both bodies |
| `ExchangeRecorder.Start` | `record()`, which also returns a list | `record(run)`, which gives `run` the list, and `recordAll` for the setup of a test runner | `ExchangeRecorder.start()`, which can also call a function for each request, and `recordAll` for the setup of a test framework |
| `WithBasicAuth`, `WithBearerToken` | `basic_auth()`. A bearer token is a header. | `basicAuth()`. A bearer token is a header. | `Client.basicAuth()`. A bearer token is a header. |
| `Timeout`, `WithTimeout` | `timeout=`, 100 seconds by default, as in .NET | `timeout`, 100 seconds by default, in milliseconds | `timeout`, 100 seconds by default, as a `Duration` |

## Rules that a file can't hold

Each language has its own tests for these:

- No retries, no log and no cookies unless somebody asks for them.
- A status such as 404 or 500 is a response and not an error.
- A timeout covers the whole request, with redirects and the body.
- A redirect never takes `Authorization` along, and never goes from HTTPS to HTTP.
- An error message never has a secret in it, not even in an address or for a header that can't be sent.
- A recording sees only the requests of its own test, also the ones without a response.

## Changing something

- **A new option, a changed rule or a bug:** add the case here first, and then change every language in the same pull request. If one has to wait, say so in the table and add a backlog item.
- Never delete or weaken a case to get a language to pass.
