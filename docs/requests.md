# Building requests

[Guide index](index.md)

`ServiceRequest` is a mutable request description. Each execution creates a new
`HttpRequestMessage`; you can reuse a description sequentially, but must not
modify it or its collections/options during execution. Prefer one description
per test rather than sharing mutable request state between parallel tests.

## Route resolution

| Configuration | Resolved URL |
| --- | --- |
| `BaseUrl = "https://example.test/api/"`, `Route = "/items"` | `https://example.test/api/items` |
| `BaseUrl = "https://example.test/api"`, `Route = "items"` | `https://example.test/api/items` |
| `BaseUrl = "https://example.test/api/"`, absolute `Route = "https://other.test/items"` | `https://other.test/items` |
| No `BaseUrl`, configured `HttpClient.BaseAddress = new Uri("https://example.test/api/")`, `Route = "items"` | `https://example.test/api/items` |

`BaseUrl` must be absolute HTTP(S). With a nonempty route, its query and fragment
are removed before combining; put route-specific query text on `Route` or use
query parameters. With an empty route, the base URL's query and fragment remain.
Relative segments such as `..` are resolved by .NET URI rules.
With `BaseUrl`, a first segment such as `items:search` is treated as a path. Without
it, write `./items:search` so .NET does not read `items:` as a URI scheme.

The `BaseUrl` path-append behavior differs from `HttpClient.BaseAddress`:
without `BaseUrl`, a leading slash replaces the base-address path and a base
address without a trailing slash treats its final segment as a file.
Use a trailing slash and relative route when keeping a configured client's path.
The default shared client has no base address and cannot send a relative URI.
There is no DTO-based route discovery.

## Path parameters

```csharp
var request = new ServiceRequest { BaseUrl = "https://example.test/", Route = "users/{id}/orders/{order}" };
request.PathParams["id"] = "a/b";
request.PathParams["order"] = "7";
// https://example.test/users/a%2Fb/orders/7
```

Values are escaped with `Uri.EscapeDataString`; names are case-sensitive. Every
occurrence of a placeholder is replaced and `Route` itself is not modified.
Execution throws `InvalidOperationException` when a name is not in the route, or a
value is null, empty, `.` or `..`, because each would silently call a different URL.
Placeholders without a matching entry are sent as escaped literal text.

## Query parameters

```csharp
var request = new ServiceRequest { Route = "https://example.test/items?active=true#details" };
request.QueryParams["search"] = "a&b";
request.QueryParams["empty"] = null;
request.AddParameters([
    new ServiceParameter { Name = "tag", Value = "one", Type = ServiceParameterType.QueryString },
    new ServiceParameter { Name = "tag", Value = "two", Type = ServiceParameterType.QueryString }
]);
// ...?active=true&search=a%26b&empty=&tag=one&tag=two#details
```

`QueryParams` is a dictionary, so use `RequestParameters` for repeated keys.
Additional query parameters are appended after dictionary entries. Names and
values are escaped with `Uri.EscapeDataString`; provide unescaped input.
Existing route query text is retained rather than re-encoded. A fragment stays
after the query in the URI, but HTTP does not transmit fragments to the server.

## Methods and body precedence

The default method is GET. Set `Method` explicitly for POST, PUT, PATCH, DELETE,
or any other method; adding a body or form does not change it.

The first applicable body source wins:

1. `Json` when non-null, including an empty string.
2. The last `ServiceParameterType.RequestBody` value.
3. `DataObject`: strings are raw content; other objects use `JsonSerializer.Serialize`.

```csharp
var request = new ServiceRequest
{
    Route = "https://example.test/items",
    Method = HttpMethod.Post,
    Json = "{\"name\":\"raw\"}"
};
```

Raw body parameters do not use their `Name` to wrap the body. `JsonOptions`
controls object serialization and typed response deserialization. Without
request options, serialization uses System.Text.Json defaults (including
property names and ISO date formatting), while typed service responses use
case-insensitive property matching.

```csharp
request.Json = null;
request.DataObject = new { Name = "sample" };
request.JsonOptions = new System.Text.Json.JsonSerializerOptions
{
    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
};
```

Treat options as immutable once used; System.Text.Json can freeze an options
instance after serialization. Fetchly does not change configured options.

## Forms

```csharp
var request = new ServiceRequest
{
    Route = "https://example.test/forms",
    Method = HttpMethod.Post
};
request.FormParameters["name"] = "a&b z";
// SentBody: name=a%26b+z
```

Form fields use `FormUrlEncodedContent`. A form combined with a selected JSON/raw
body throws `InvalidOperationException`. Set a method yourself; the library
does not force POST.

## File uploads

```csharp
var request = new ServiceRequest { Route = "https://example.test/documents", Method = HttpMethod.Post };
request.FormParameters["title"] = "Report";
request.Files.Add(new ServiceRequestFile("file", "report.pdf", File.ReadAllBytes("report.pdf"), "application/pdf"));
```

When `Files` has entries the request is sent as `multipart/form-data`: form fields
first, then files in order. Content is held in memory so the request can be executed
again. `SentBody` is null for uploads. Combining files with a JSON/raw body, or setting
`Content-Type` yourself, throws `InvalidOperationException`. For streamed or other
multipart formats use the [low-level HttpRequestMessage path](api-reference.md).

## Timeouts

`Timeout` limits one execution, including response buffering. The shorter of it and
the client's own timeout applies. Expiry throws `TaskCanceledException` with an inner
`TimeoutException`. Null, the default, leaves only the client's timeout.

## Headers and unsupported parameter types

```csharp
request.Headers["Accept"] = "application/json";
request.Headers["X-Request-Id"] = Guid.NewGuid().ToString();
```

Header names are case-insensitive. Headers first target the request, then its
content. A `Content-Type` header replaces the JSON/form media type when content
exists. An inapplicable header throws; it is not silently discarded.
Do not add content-only headers without a body.

`ServiceParameterType` supports only `QueryString` and `RequestBody`. Headers
belong in `Headers`, and path segments in `PathParams`.
Unknown parameter types throw `ArgumentOutOfRangeException`.
Never put credentials in checked-in example bodies or query strings.
