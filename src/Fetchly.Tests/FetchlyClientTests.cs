using System.Net;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Fetchly.Tests;

[TestClass]
public sealed class FetchlyClientTests
{
    [TestMethod]
    public void SynchronousSendReturnsErrorsAsResponsesAndPropagatesFailures()
    {
        using var scope = TestLogs.BeginScope();
        using var http = new HttpClient(new StubHandler((message, token) =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                RequestMessage = message,
                Content = new StringContent("{\"Name\":\"error\"}")
            });
        }));
        var client = new FetchlyClient(http);
        using (var message = new HttpRequestMessage(HttpMethod.Get, "https://example.test/"))
        using (var response = client.Send(message))
        {
            response.StatusCode.IsEqualTo(HttpStatusCode.BadRequest, "HTTP error remains inspectable");
            response.ReadJson<Model>()!.Name.IsEqualTo("error", "explicit JSON parsing");
        }
        using var second = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        using var reused = client.Send(second);
        reused.StatusCode.IsEqualTo(HttpStatusCode.BadRequest, "client retained after response disposal");
        ((Action)(() => client.Send(null!))).ThrowsExactly<ArgumentNullException>("null request");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var canceled = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        ((Action)(() => client.Send(canceled, cancellation.Token))).ThrowsExactly<TaskCanceledException>("sync send cancellation");
        using var failing = new HttpClient(new StubHandler((_, _) => throw new HttpRequestException("offline")));
        using var failed = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        ((Action)(() => new FetchlyClient(failing).Send(failed))).ThrowsExactly<HttpRequestException>("original exception is not wrapped");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task SendsRequestAndReturnsResponseDetails()
    {
        using var scope = TestLogs.BeginScope();
        using var handler = new StubHandler((request, _) =>
        {
            request.Method.IsEqualTo(HttpMethod.Patch, "method");
            request.Headers.GetValues("X-Test").Single().IsEqualTo("value", "header");
            var response = new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                RequestMessage = request,
                Content = new StringContent("{\"name\":\"sample\"}", Encoding.UTF8, "application/json")
            };
            response.Headers.Add("X-Response", "present");
            return Task.FromResult(response);
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new FetchlyClient(http);
        using var request = new HttpRequestMessage(HttpMethod.Patch, "items?id=a%20b");
        request.Headers.Add("X-Test", "value");
        request.Content = new StringContent("{\"x\":1}", Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        ((int)response.StatusCode).IsEqualTo(409, "status");
        response.IsSuccessStatusCode.IsEqualTo(false, "unsuccessful");
        response.Content.IsEqualTo("{\"name\":\"sample\"}", "error body");
        response.Headers.GetValues("X-Response").Single().IsEqualTo("present", "response header");
        response.FinalUri!.AbsoluteUri.IsEqualTo("https://example.test/items?id=a%20b", "final URI");
        (response.Elapsed >= TimeSpan.Zero).IsEqualTo(true, "elapsed");
        response.ReadJson<JsonElement>().GetProperty("name").GetString().IsEqualTo("sample", "JSON body");
        response.Message.Content.Headers.ContentType!.MediaType.IsEqualTo("application/json", "content header");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ReadsSuccessAndHonorsJsonOptions()
    {
        using var scope = TestLogs.BeginScope();
        using var http = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"NAME\":\"ok\"}") })));
        var client = new FetchlyClient(http);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        using var response = await client.SendAsync(request);
        response.IsSuccessStatusCode.IsEqualTo(true, "successful");
        response.ReadJson<Model>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.Name.IsEqualTo("ok", "case insensitive");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task PropagatesCancellationAndTransportErrors()
    {
        using var scope = TestLogs.BeginScope();
        using var http = new HttpClient(new StubHandler((_, token) =>
        {
            token.ThrowIfCancellationRequested();
            throw new HttpRequestException("offline");
        }));
        var client = new FetchlyClient(http);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await ((Func<Task>)(() => client.SendAsync(request, cancellation.Token))).ThrowsExactlyAsync<TaskCanceledException>("cancelled");
        using var second = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        var error = await ((Func<Task>)(() => client.SendAsync(second))).ThrowsExactlyAsync<HttpRequestException>("transport exception");
        error?.Message.IsEqualTo("offline", "transport error");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ValidatesArgumentsAndSurfacesInvalidJson()
    {
        using var scope = TestLogs.BeginScope();
        ((Action)(() => _ = new FetchlyClient(null!))).ThrowsExactly<ArgumentNullException>("null client");
        using var http = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not json") })));
        var client = new FetchlyClient(http);
        await ((Func<Task>)(() => client.SendAsync(null!))).ThrowsExactlyAsync<ArgumentNullException>("null request");
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        using var response = await client.SendAsync(request);
        ((Action)(() => response.ReadJson<Model>())).ThrowsExactly<JsonException>("invalid JSON");
        response.Content.IsEqualTo("not json", "raw content remains available");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task RespectsClientBufferLimit()
    {
        using var scope = TestLogs.BeginScope();
        using var http = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("123456789") })))
        {
            MaxResponseContentBufferSize = 4
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        await ((Func<Task>)(() => new FetchlyClient(http).SendAsync(request))).ThrowsExactlyAsync<HttpRequestException>("response limit");
        http.MaxResponseContentBufferSize.IsEqualTo(4L, "limit unchanged");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task DisposesResponseWhenContentCannotBeDecoded()
    {
        using var scope = TestLogs.BeginScope();
        var content = new TrackingContent();
        content.Headers.ContentType!.CharSet = "invalid-encoding-name";
        using var http = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.test/");
        await ((Func<Task>)(() => new FetchlyClient(http).SendAsync(request))).ThrowsExactlyAsync<InvalidOperationException>("invalid encoding");
        content.Disposed.IsEqualTo(true, "response content disposed on decoding failure");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task SendsFormBodyAndPreservesQuery()
    {
        using var scope = TestLogs.BeginScope();
        using var http = new HttpClient(new StubHandler(async (request, token) =>
        {
            request.RequestUri!.Query.IsEqualTo("?existing=1&q=a%26b", "query");
            request.Content!.Headers.ContentType!.MediaType.IsEqualTo("application/x-www-form-urlencoded", "form type");
            (await request.Content.ReadAsStringAsync(token)).IsEqualTo("name=a%26b", "form encoding");
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }));
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://example.test/items?existing=1&q=a%26b")
        {
            Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("name", "a&b")])
        };
        using var response = await new FetchlyClient(http).SendAsync(request);
        response.IsSuccessStatusCode.IsEqualTo(true, "no content success");
        response.Content.IsEqualTo(string.Empty, "empty body");
        scope.Log.ThrowIfFailed();
    }

#if FETCHLY_NETSTANDARD
    [TestMethod]
    public void UsesNetStandardAsset()
    {
        using var scope = TestLogs.BeginScope();
        var target = typeof(FetchlyClient).Assembly.GetCustomAttributes(typeof(TargetFrameworkAttribute), false)
            .Cast<TargetFrameworkAttribute>().Single().FrameworkName;
#if FETCHLY_NETSTANDARD21
        target.IsEqualTo(".NETStandard,Version=v2.1", "netstandard asset");
#else
        target.IsEqualTo(".NETStandard,Version=v2.0", "netstandard asset");
#endif
        scope.Log.ThrowIfFailed();
    }
#endif

    private sealed class Model
    {
        public string? Name { get; set; }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return send(request, cancellationToken);
        }
    }

    private sealed class TrackingContent() : StringContent("response")
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = disposing;
            base.Dispose(disposing);
        }
    }
}
