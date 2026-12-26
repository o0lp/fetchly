using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.Tests;

[TestClass]
public sealed class ServiceRequestTests
{
    [TestMethod]
    public async Task QueryAndAdditionalParametersProduceEncodedFinalUrl()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client((message, _) =>
        {
            message.Method.IsEqualTo(HttpMethod.Get, "method");
            message.RequestUri!.AbsoluteUri.IsEqualTo("https://example.test/api/items?existing=1&search=a%26b&extra=x%20y", "query");
            message.Headers.GetValues("X-Test").Single().IsEqualTo("value", "header");
            return Task.FromResult(Reply(message, HttpStatusCode.OK, "{\"name\":\"value\"}"));
        });
        var request = new ServiceRequest { BaseUrl = "https://example.test/api/", Route = "/items?existing=1" };
        request.Headers.Add("X-Test", "value");
        request.QueryParams.Add("search", "a&b");
        request.AddParameters([new ServiceParameter { Name = "extra", Value = "x y", Type = ServiceParameterType.QueryString }]);
        using var result = await request.ExecuteAsync<Model>(new FetchlyClient(http));
        result.Data!.Name.IsEqualTo("value", "typed data");
        ((int)result.Response.HttpStatusCode).IsEqualTo(200, "status");
        result.Response.IsSuccessStatusCode.IsEqualTo(true, "success");
        result.Response.FinalUri!.AbsoluteUri.IsEqualTo("https://example.test/api/items?existing=1&search=a%26b&extra=x%20y", "final URL");
        (result.Response.ExecutionTime >= TimeSpan.Zero).IsEqualTo(true, "elapsed");
        result.Response.Headers.GetValues("X-Reply").Single().IsEqualTo("ok", "response headers");
        result.Response.SentBody.IsEqualTo(null, "no body");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ObjectAndRawJsonBodiesAreSentWithTheSelectedMethod()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client(async (message, token) =>
        {
            message.Method.IsEqualTo(HttpMethod.Put, "method");
            var body = await message.Content!.ReadAsStringAsync(token);
            return Reply(message, HttpStatusCode.Created, body);
        });
        var request = new ServiceRequest
        {
            Route = "https://example.test/items",
            Method = HttpMethod.Put,
            DataObject = new Model { Name = "object" }
        };
        using (var result = await request.ExecuteAsync<Model>(new FetchlyClient(http)))
        {
            result.Data!.Name.IsEqualTo("object", "object roundtrip");
            result.Response.SentBody.IsEqualTo("{\"Name\":\"object\"}", "serialized body");
        }
        request.Json = "{\"Name\":\"raw\"}";
        request.AddParameters([new ServiceParameter { Type = ServiceParameterType.RequestBody, Value = "{\"Name\":\"parameter\"}" }]);
        using (var result = await request.ExecuteAsync<Model>(new FetchlyClient(http)))
        {
            result.Data!.Name.IsEqualTo("raw", "raw JSON wins");
            result.Response.SentBody.IsEqualTo(request.Json, "sent JSON");
        }
        request.Json = null;
        using (var result = await request.ExecuteAsync<Model>(new FetchlyClient(http)))
        {
            result.Data!.Name.IsEqualTo("parameter", "body parameter wins over object");
        }
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ErrorEmptyHtmlAndConflictResponsesRemainInspectable()
    {
        using var scope = TestLogs.BeginScope();
        var responses = new Queue<(HttpStatusCode, string, string)>(
        [
            (HttpStatusCode.NotFound, "{\"Name\":\"error\"}", "application/json"),
            (HttpStatusCode.NoContent, "", "application/json"),
            (HttpStatusCode.OK, "<html/>", "text/html"),
            (HttpStatusCode.Conflict, "{\"Name\":\"conflict\"}", "application/json")
        ]);
        using var http = Client((message, _) =>
        {
            var (status, content, media) = responses.Dequeue();
            return Task.FromResult(Reply(message, status, content, media));
        });
        var request = new ServiceRequest { Route = "https://example.test/" };
        using (var result = await request.ExecuteAsync<Model>(new FetchlyClient(http)))
        {
            (result.Data is null).IsEqualTo(true, "error data");
            result.Response.Content.IsEqualTo("{\"Name\":\"error\"}", "error body");
        }
        using (var result = await request.ExecuteAsync<Model>(new FetchlyClient(http)))
        {
            (result.Data is null).IsEqualTo(true, "empty data");
        }
        using (var result = await request.ExecuteAsync<Model>(new FetchlyClient(http)))
        {
            (result.Data is null).IsEqualTo(true, "HTML data");
            result.Response.Content.IsEqualTo("<html/>", "HTML content");
        }
        using (var result = await request.ExecuteAsync<Model>(new FetchlyClient(http)))
        {
            result.Data!.Name.IsEqualTo("conflict", "conflict data");
        }
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task RelativeRouteRawBodyAndContentHeaderAreSupported()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client(async (message, token) =>
        {
            message.RequestUri!.AbsoluteUri.IsEqualTo("https://example.test/root/items?q=", "relative URI");
            message.Content!.Headers.ContentType!.MediaType.IsEqualTo("application/custom", "content header");
            (await message.Content.ReadAsStringAsync(token)).IsEqualTo("raw", "raw body");
            return Reply(message, HttpStatusCode.OK, "hello", "text/plain");
        });
        http.BaseAddress = new Uri("https://example.test/root/");
        var request = new ServiceRequest { Route = "items?q=", Method = HttpMethod.Post, DataObject = "raw" };
        request.Headers.Add("Content-Type", "application/custom");
        using var response = await request.ExecuteAsync(new FetchlyClient(http));
        response.Content.IsEqualTo("hello", "plain body");
        (response.ReadData<Model>() is null).IsEqualTo(true, "plain data");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task InvalidRequestsAndJsonErrorsSurface()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client((message, _) => Task.FromResult(Reply(message, HttpStatusCode.OK, "not json")));
        var client = new FetchlyClient(http);
        var request = new ServiceRequest { Route = "https://example.test/" };
        ((Action)(() => request.AddParameters(null!))).ThrowsExactly<ArgumentNullException>("null parameters");
        await ((Func<Task>)(() => request.ExecuteAsync(null!))).ThrowsExactlyAsync<ArgumentNullException>("null client");
        await ((Func<Task>)(() => request.ExecuteAsync<Model>(client))).ThrowsExactlyAsync<JsonException>("invalid JSON");
        request.Route = "item";
        request.BaseUrl = "not a URL";
        await ((Func<Task>)(() => request.ExecuteAsync(client))).ThrowsExactlyAsync<InvalidOperationException>("invalid base URL");
        request.BaseUrl = null;
        request.RequestParameters.Add(new ServiceParameter { Type = (ServiceParameterType)999 });
        await ((Func<Task>)(() => request.ExecuteAsync(client))).ThrowsExactlyAsync<ArgumentOutOfRangeException>("invalid parameter");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ObjectDateAndEnvelopeDataCanBeInspected()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client(async (message, token) =>
        {
            var body = await message.Content!.ReadAsStringAsync(token);
            body.Contains("\"2024-01-15T10:30:45Z\"", StringComparison.Ordinal).IsEqualTo(true, "ISO date");
            return Reply(message, HttpStatusCode.OK, "{\"data\":[{\"name\":\"sample\"}]}");
        });
        var request = new ServiceRequest
        {
            BaseUrl = "https://ignored.test/",
            Route = "https://example.test/items",
            Method = HttpMethod.Post,
            DataObject = new { created = new DateTime(2024, 1, 15, 10, 30, 45, DateTimeKind.Utc) }
        };
        using var result = await request.ExecuteAsync<JsonElement>(new FetchlyClient(http));
        result.Data.GetProperty("data")[0].GetProperty("name").GetString().IsEqualTo("sample", "envelope");
        result.Response.FinalUri!.Host.IsEqualTo("example.test", "absolute route wins");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task CancellationPropagatesFromServiceRequest()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client((_, token) =>
        {
            token.ThrowIfCancellationRequested();
            throw new HttpRequestException("unexpected");
        });
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var request = new ServiceRequest { Route = "https://example.test/" };
        await ((Func<Task>)(() => request.ExecuteAsync(new FetchlyClient(http), cancellation.Token)))
            .ThrowsExactlyAsync<TaskCanceledException>("request cancellation");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task FormParametersAreEncodedAndConflictingBodiesAreRejected()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client(async (message, token) =>
        {
            message.Method.IsEqualTo(HttpMethod.Post, "form method");
            message.Content!.Headers.ContentType!.MediaType.IsEqualTo("application/x-www-form-urlencoded", "form media type");
            (await message.Content.ReadAsStringAsync(token)).IsEqualTo("name=a%26b+z", "encoded form");
            return Reply(message, HttpStatusCode.OK, "{}");
        });
        var client = new FetchlyClient(http);
        var request = new ServiceRequest { Route = "https://example.test/", Method = HttpMethod.Post };
        request.FormParameters["name"] = "a&b z";
        using (var response = await request.ExecuteAsync(client))
        {
            response.SentBody.IsEqualTo("name=a%26b+z", "sent form");
        }
        request.Json = "{}";
        await ((Func<Task>)(() => request.ExecuteAsync(client))).ThrowsExactlyAsync<InvalidOperationException>("conflicting bodies");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task GetWithQueryAndBodyCanInspectServerError()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client(async (message, token) =>
        {
            message.Method.IsEqualTo(HttpMethod.Get, "method");
            message.RequestUri!.AbsoluteUri.IsEqualTo("https://example.test/items?first=1&extra=2", "query parameters");
            (await message.Content!.ReadAsStringAsync(token)).IsEqualTo("payload", "body parameter");
            return Reply(message, HttpStatusCode.InternalServerError, "{\"error\":\"failed\"}");
        });
        var request = new ServiceRequest { BaseUrl = "https://example.test/", Route = "items" };
        request.QueryParams["first"] = "1";
        request.AddParameters([
            new ServiceParameter { Name = "extra", Value = "2", Type = ServiceParameterType.QueryString },
            new ServiceParameter { Name = "body", Value = "payload", Type = ServiceParameterType.RequestBody }
        ]);
        using var result = await request.ExecuteAsync<Model>(new FetchlyClient(http));
        ((int)result.Response.HttpStatusCode).IsEqualTo(500, "status");
        (result.Data is null).IsEqualTo(true, "no data on error");
        result.Response.Content.IsEqualTo("{\"error\":\"failed\"}", "error body");
        result.Response.SentBody.IsEqualTo("payload", "sent body");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task RepeatedQueriesAndBodyPrecedenceRemainStable()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client(async (message, token) =>
        {
            message.Method.IsEqualTo(HttpMethod.Get, "body does not change method");
            message.RequestUri!.AbsoluteUri.IsEqualTo(
                "https://example.test/items?old=%2F&tag=first&empty=&tag=x%20y&tag=%26%3D%2B#part", "query order and escaping");
            (await message.Content!.ReadAsStringAsync(token)).IsEqualTo("last", "last body parameter wins");
            return Reply(message, HttpStatusCode.OK, "{}");
        });
        var request = new ServiceRequest { Route = "https://example.test/items?old=%2F#part", DataObject = "fallback" };
        request.QueryParams["tag"] = "first";
        request.QueryParams["empty"] = null;
        request.AddParameters([
            new ServiceParameter { Name = "tag", Value = "x y", Type = ServiceParameterType.QueryString },
            new ServiceParameter { Name = "tag", Value = "&=+", Type = ServiceParameterType.QueryString },
            new ServiceParameter { Value = "first", Type = ServiceParameterType.RequestBody },
            new ServiceParameter { Value = "last", Type = ServiceParameterType.RequestBody }
        ]);
        using var response = await request.ExecuteAsync(new FetchlyClient(http));
        response.SentBody.IsEqualTo("last", "recorded body");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ConfiguredTimeoutCancelsAndClientRemainsUsable()
    {
        using var scope = TestLogs.BeginScope();
        var calls = 0;
        using var http = Client(async (message, token) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            return Reply(message, HttpStatusCode.OK, "{}");
        });
        http.Timeout = TimeSpan.FromMilliseconds(200);
        var request = new ServiceRequest { Route = "https://example.test/" };
        var client = new FetchlyClient(http);
        await ((Func<Task>)(() => request.ExecuteAsync(client))).ThrowsExactlyAsync<TaskCanceledException>("timeout propagates");
        using var response = await request.ExecuteAsync(client);
        response.IsSuccessStatusCode.IsEqualTo(true, "client usable after timeout");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [DataRow(null, "/items", "https://example.test/items")]
    [DataRow(null, "/items?active=true", "https://example.test/items?active=true")]
    [DataRow(null, "./items:search", "https://example.test/root/items:search")]
    [DataRow("https://example.test/api", "/items", "https://example.test/api/items")]
    [DataRow("https://example.test/api", "items:search?q=1", "https://example.test/api/items:search?q=1")]
    [DataRow("https://example.test/api", "v1/items:search", "https://example.test/api/v1/items:search")]
    [DataRow("https://example.test/api", "items?at=12:am", "https://example.test/api/items?at=12:am")]
    public async Task RoutesResolveIdenticallyOnEveryPlatform(string? baseUrl, string route, string expected)
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client((message, _) => Task.FromResult(Reply(message, HttpStatusCode.OK, "{}")));
        http.BaseAddress = new Uri("https://example.test/root/");
        var request = new ServiceRequest { BaseUrl = baseUrl, Route = route };
        using var response = await request.ExecuteAsync(new FetchlyClient(http));
        response.FinalUri!.AbsoluteUri.IsEqualTo(expected, "resolved URL");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [DataRow("https://example.test/", "localhost:5000/items")]
    [DataRow("https://example.test/", "ftp://example.test/items")]
    [DataRow(null, "custom:items")]
    public async Task RoutesWithAnotherSchemeReachTheHandlerUnchanged(string? baseUrl, string route)
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client((message, _) => Task.FromResult(Reply(message, HttpStatusCode.OK, "{}")));
        var request = new ServiceRequest { BaseUrl = baseUrl, Route = route };
        using var response = await request.ExecuteAsync(new FetchlyClient(http));
        response.FinalUri!.OriginalString.IsEqualTo(route, "not rewritten as a path");
        scope.Log.ThrowIfFailed();
    }

    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        => new(new StubHandler(send));

    private static HttpResponseMessage Reply(HttpRequestMessage request, HttpStatusCode status, string body, string media = "application/json")
    {
        var response = new HttpResponseMessage(status) { RequestMessage = request, Content = new StringContent(body, Encoding.UTF8, media) };
        response.Headers.Add("X-Reply", "ok");
        return response;
    }

    private sealed class Model
    {
        public string? Name { get; set; }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
