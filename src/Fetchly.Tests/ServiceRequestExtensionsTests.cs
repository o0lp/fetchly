using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.Tests;

[TestClass]
public sealed class ServiceRequestExtensionsTests
{
    [TestMethod]
    [SuppressMessage("Reliability", "CA1849:Call async methods when in an async method", Justification = "Tests synchronous entry points alongside the asynchronous loopback server.")]
    public async Task DefaultTransportSupportsRawTypedAndRepeatedExecutionWithoutSharingCookies()
    {
        using var scope = TestLogs.BeginScope();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var server = ServeAsync(listener, timeout.Token);
        var request = new ServiceRequest { BaseUrl = address, Route = "items" };
        request.QueryParams["search"] = "a&b";
        using (var response = await request.ExecuteAsync(timeout.Token))
        {
            response.Content.IsEqualTo("{\"name\":\"sample\"}", "raw response");
            response.FinalUri!.AbsoluteUri.IsEqualTo(address + "items?search=a%26b", "encoded URL");
        }
        using (var result = await request.ExecuteAsync<Model>(timeout.Token))
        {
            result.Data!.Name.IsEqualTo("sample", "typed response after raw disposal");
            result.Response.HttpStatusCode.IsEqualTo(HttpStatusCode.OK, "typed status");
        }
        using (var response = await request.ExecuteAsync())
        {
            response.IsSuccessStatusCode.IsEqualTo(true, "parameterless execution after typed disposal");
        }
        using (var response = request.Execute(timeout.Token))
        {
            response.Content.IsEqualTo("{\"name\":\"sample\"}", "synchronous raw default");
        }
        using (var result = request.Execute<Model>(timeout.Token))
        {
            result.Data!.Name.IsEqualTo("sample", "synchronous typed default");
        }
        var headers = await server;
        headers.All(header => !header.Contains("Cookie:", StringComparison.OrdinalIgnoreCase))
            .IsEqualTo(true, "shared transport never replays Set-Cookie");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [SuppressMessage("Reliability", "CA1849:Call async methods when in an async method", Justification = "Verifies the same configured client through both synchronous and asynchronous APIs.")]
    public async Task ConfiguredClientPreservesSettingsJsonOptionsAndOwnership()
    {
        using var scope = TestLogs.BeginScope();
        using var handler = new StubHandler(async (message, token) =>
        {
            message.RequestUri!.AbsoluteUri.IsEqualTo("https://example.test/api/items", "client base address");
            message.Headers.GetValues("X-Configured").Single().IsEqualTo("yes", "default headers");
            (await message.Content!.ReadAsStringAsync(token)).IsEqualTo("{\"name\":\"sample\"}", "JSON options serialize");
            return new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                RequestMessage = message,
                Content = new StringContent("{\"name\":\"reply\"}", Encoding.UTF8, "application/json")
            };
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/api/"), Timeout = TimeSpan.FromSeconds(3) };
        http.DefaultRequestHeaders.Add("X-Configured", "yes");
        var request = new ServiceRequest
        {
            Client = new FetchlyClient(http),
            Route = "items",
            Method = HttpMethod.Post,
            DataObject = new Model { Name = "sample" },
            JsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }
        };
        using (var result = await request.ExecuteAsync<Model>())
        {
            result.Data!.Name.IsEqualTo("reply", "JSON options deserialize on conflict");
        }
        using (var response = await request.ExecuteAsync())
        {
            response.HttpStatusCode.IsEqualTo(HttpStatusCode.Conflict, "client reusable after result disposal");
        }
        using (var result = request.Execute<Model>())
        {
            result.Data!.Name.IsEqualTo("reply", "synchronous configured JSON options");
        }
        using (var response = request.Execute())
        {
            response.HttpStatusCode.IsEqualTo(HttpStatusCode.Conflict, "synchronous configured raw");
        }
        http.Timeout.IsEqualTo(TimeSpan.FromSeconds(3), "timeout unchanged");
        using var limited = new HttpClient(new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("too large")
        })))
        { MaxResponseContentBufferSize = 1 };
        request.Client = new FetchlyClient(limited);
        request.Route = "https://example.test/";
        await ((Func<Task>)(() => request.ExecuteAsync())).ThrowsExactlyAsync<HttpRequestException>("configured buffer limit");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [SuppressMessage("Reliability", "CA1849:Call async methods when in an async method", Justification = "Verifies explicit-client precedence for both execution modes.")]
    public async Task ExplicitClientOverridesRequestClientForBothEntryPoints()
    {
        using var scope = TestLogs.BeginScope();
        using var unused = new HttpClient(new StubHandler((_, _) => throw new InvalidOperationException("request client must not run")));
        using var http = new HttpClient(new StubHandler((message, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = message,
            Content = new StringContent("{\"Name\":\"explicit\"}", Encoding.UTF8, "application/json")
        })));
        var request = new ServiceRequest { Client = new FetchlyClient(unused), Route = "https://example.test/" };
        var client = new FetchlyClient(http);
        using var raw = await request.ExecuteAsync(client);
        using var typed = await request.ExecuteAsync<Model>(client);
        raw.HttpStatusCode.IsEqualTo(HttpStatusCode.OK, "old raw entry point");
        typed.Data!.Name.IsEqualTo("explicit", "old typed entry point");
        using var syncRaw = request.Execute(client);
        using var syncTyped = request.Execute<Model>(client);
        syncRaw.HttpStatusCode.IsEqualTo(HttpStatusCode.OK, "synchronous explicit raw overrides property");
        syncTyped.Data!.Name.IsEqualTo("explicit", "synchronous explicit typed overrides property");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task RequestOnlyExecutionPropagatesCancellationAndTransportErrors()
    {
        using var scope = TestLogs.BeginScope();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var request = new ServiceRequest { Route = "http://127.0.0.1/" };
        await ((Func<Task>)(() => request.ExecuteAsync(cancellation.Token)))
            .ThrowsExactlyAsync<TaskCanceledException>("default raw cancellation");
        await ((Func<Task>)(() => request.ExecuteAsync<Model>(cancellation.Token)))
            .ThrowsExactlyAsync<TaskCanceledException>("default typed cancellation");
        using var http = new HttpClient(new StubHandler((_, token) =>
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("expected cancellation");
        }));
        request.Client = new FetchlyClient(http);
        await ((Func<Task>)(() => request.ExecuteAsync(cancellation.Token)))
            .ThrowsExactlyAsync<TaskCanceledException>("configured cancellation");
        using var failing = new HttpClient(new StubHandler((_, _) => throw new HttpRequestException("transport failure")));
        request.Client = new FetchlyClient(failing);
        await ((Func<Task>)(() => request.ExecuteAsync<Model>()))
            .ThrowsExactlyAsync<HttpRequestException>("configured transport failure");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ConfiguredClientReceivesCancellationAfterExecutionStarts()
    {
        using var scope = TestLogs.BeginScope();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new StubHandler(async (_, token) =>
        {
            started.SetResult(token.CanBeCanceled);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var request = new ServiceRequest { Client = new FetchlyClient(http), Route = "https://example.test/" };
        var execution = request.ExecuteAsync<Model>(cancellation.Token);
        (await started.Task.WaitAsync(cancellation.Token)).IsEqualTo(true, "handler gets cancellable token");
        await cancellation.CancelAsync();
        await ((Func<Task>)(() => execution)).ThrowsExactlyAsync<TaskCanceledException>("in-flight cancellation");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task RequestOnlyExecutionRejectsNullRequestsAndRelativeUrlsWithoutAConfiguredClient()
    {
        using var scope = TestLogs.BeginScope();
        await ((Func<Task>)(() => ServiceRequestExtensions.ExecuteAsync(null!)))
            .ThrowsExactlyAsync<ArgumentNullException>("raw null request");
        await ((Func<Task>)(() => ServiceRequestExtensions.ExecuteAsync<Model>(null!)))
            .ThrowsExactlyAsync<ArgumentNullException>("typed null request");
        var request = new ServiceRequest { Route = "items" };
        await ((Func<Task>)(() => request.ExecuteAsync()))
            .ThrowsExactlyAsync<InvalidOperationException>("default transport requires absolute URL");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public void SynchronousExecutionPreservesExceptionsCancellationAndNullValidation()
    {
        using var scope = TestLogs.BeginScope();
        using var http = new HttpClient(new StubHandler((_, _) => throw new HttpRequestException("transport failure")));
        var client = new FetchlyClient(http);
        var request = new ServiceRequest { Route = "https://example.test/", Client = client };
        ((Action)(() => request.Execute())).ThrowsExactly<HttpRequestException>("sync raw original exception");
        ((Action)(() => request.Execute<Model>())).ThrowsExactly<HttpRequestException>("sync typed original exception");
        ((Action)(() => request.Execute(client))).ThrowsExactly<HttpRequestException>("sync explicit raw exception");
        ((Action)(() => request.Execute<Model>(client))).ThrowsExactly<HttpRequestException>("sync explicit typed exception");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        request.Client = null;
        ((Action)(() => request.Execute(cancellation.Token))).ThrowsExactly<TaskCanceledException>("sync raw canceled");
        ((Action)(() => request.Execute<Model>(cancellation.Token))).ThrowsExactly<TaskCanceledException>("sync typed canceled");
        using var cancellable = new HttpClient(new StubHandler((_, token) =>
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("expected cancellation");
        }));
        var cancelClient = new FetchlyClient(cancellable);
        ((Action)(() => request.Execute(cancelClient, cancellation.Token))).ThrowsExactly<TaskCanceledException>("sync explicit raw canceled");
        ((Action)(() => request.Execute<Model>(cancelClient, cancellation.Token))).ThrowsExactly<TaskCanceledException>("sync explicit typed canceled");
        ((Action)(() => ServiceRequestExtensions.Execute(null!))).ThrowsExactly<ArgumentNullException>("sync raw null request");
        ((Action)(() => ServiceRequestExtensions.Execute<Model>(null!))).ThrowsExactly<ArgumentNullException>("sync typed null request");
        ((Action)(() => ServiceRequestExtensions.Execute(null!, client))).ThrowsExactly<ArgumentNullException>("sync explicit raw null request");
        ((Action)(() => ServiceRequestExtensions.Execute<Model>(null!, client))).ThrowsExactly<ArgumentNullException>("sync explicit typed null request");
        ((Action)(() => request.Execute(client: null!))).ThrowsExactly<ArgumentNullException>("sync null client");
        ((Action)(() => request.Execute<Model>(client: null!))).ThrowsExactly<ArgumentNullException>("sync typed null client");
        scope.Log.ThrowIfFailed();
    }

    private static async Task<List<string>> ServeAsync(TcpListener listener, CancellationToken token)
    {
        var requests = new List<string>();
        for (var index = 0; index < 5; index++)
        {
            using var connection = await listener.AcceptTcpClientAsync(token);
            await using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var headers = new StringBuilder();
            string? line;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(token)))
            {
                headers.AppendLine(line);
            }
            requests.Add(headers.ToString());
            const string body = "{\"name\":\"sample\"}";
            var reply = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nSet-Cookie: session=test; Path=/\r\nConnection: close\r\n\r\n{body}");
            await stream.WriteAsync(reply, token);
        }
        return requests;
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
