using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using Fetchly.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.Tests;

[TestClass]
public sealed class ServiceRequestFeatureTests
{
    [TestMethod]
    [DataRow("a/b c?d#é", "a%2Fb%20c%3Fd%23%C3%A9")]
    [DataRow("{other}", "%7Bother%7D")]
    [DataRow("a..b", "a..b")]
    public async Task PathParametersAreEscapedIntoTheRoute(string value, string expected)
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client((message, _) => Reply(message));
        var request = new ServiceRequest { BaseUrl = "https://example.test/api", Route = "items/{id}/parts/{other}" }
            .WithPathParam("id", value)
            .WithPathParam("other", "7");
        using var response = await request.ExecuteAsync(new FetchlyClient(http));
        response.FinalUri!.AbsoluteUri.IsEqualTo($"https://example.test/api/items/{expected}/parts/7", "escaped path");
        request.Route.IsEqualTo("items/{id}/parts/{other}", "route template is reusable");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [DataRow("missing", "1")]
    [DataRow("ID", "1")]
    [DataRow("id", "..")]
    [DataRow("id", ".")]
    [DataRow("id", "")]
    [DataRow("id", null)]
    public async Task InvalidPathParametersThrowInsteadOfChangingTheTarget(string name, string? value)
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client((message, _) => Reply(message));
        var request = new ServiceRequest { Route = "https://example.test/items/{id}" }.WithPathParam(name, value!);
        await ((Func<Task>)(() => request.ExecuteAsync(new FetchlyClient(http)))).ThrowsExactlyAsync<InvalidOperationException>("invalid path parameter");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task BracesAreUntouchedWithoutPathParameters()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client((message, _) => Reply(message));
        using var response = await new ServiceRequest { Route = "https://example.test/{id}" }.ExecuteAsync(new FetchlyClient(http));
        response.FinalUri!.AbsoluteUri.IsEqualTo("https://example.test/%7Bid%7D", "1.0 behavior preserved");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task FilesAreSentAsMultipartAndTheRequestIsReusable()
    {
        using var scope = TestLogs.BeginScope();
        var bodies = new List<string>();
        using var http = Client(async (message, token) =>
        {
            var type = message.Content!.Headers.ContentType!;
            type.MediaType.IsEqualTo("multipart/form-data", "media type");
            var boundary = type.Parameters.Single().Value!;
            boundary.Contains('"', StringComparison.Ordinal).IsEqualTo(false, "unquoted boundary");
            var bytes = await message.Content.ReadAsByteArrayAsync(token);
            bodies.Add(Encoding.Latin1.GetString(bytes).Replace(boundary, "B", StringComparison.Ordinal));
            return await Reply(message);
        });
        var request = new ServiceRequest { Route = "https://example.test/upload", Method = HttpMethod.Post }
            .WithFormField("title", "a&b")
            .WithFile("document", "a\"b\r\n.bin", [0, 255, 13, 10], "application/pdf");
        for (var run = 0; run < 2; run++)
        {
            using var response = await request.ExecuteAsync(new FetchlyClient(http));
            (response.SentBody is null).IsEqualTo(true, "binary bodies are not recorded as text");
        }
        const string expected = "--B\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Disposition: form-data; name=\"title\"\r\n\r\na&b\r\n"
            + "--B\r\nContent-Type: application/pdf\r\nContent-Disposition: form-data; name=\"document\"; filename=\"a%22b%0D%0A.bin\"\r\n\r\n\0\u00ff\r\n\r\n--B--\r\n";
        bodies[0].IsEqualTo(expected, "exact multipart body");
        bodies[1].IsEqualTo(expected, "second execution");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task NonAsciiFileNamesUseTheExtendedParameter()
    {
        using var scope = TestLogs.BeginScope();
        var disposition = string.Empty;
        using var http = Client((message, _) =>
        {
            disposition = ((MultipartFormDataContent)message.Content!).Single().Headers.ContentDisposition!.ToString();
            return Reply(message);
        });
        using var response = await new ServiceRequest { Route = "https://example.test/" }.WithFile("f", "é.txt", []).ExecuteAsync(new FetchlyClient(http));
        disposition.ContainsText("filename*=utf-8''%C3%A9.txt", "RFC 5987 name");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task InvalidFilesAndConflictingUploadSettingsAreRejected()
    {
        using var scope = TestLogs.BeginScope();
        ((Action)(() => _ = new ServiceRequestFile("", "a", []))).ThrowsExactly<ArgumentException>("field name");
        ((Action)(() => _ = new ServiceRequestFile("a", "", []))).ThrowsExactly<ArgumentException>("file name");
        ((Action)(() => _ = new ServiceRequestFile("a", "a", null!))).ThrowsExactly<ArgumentNullException>("content");
        ((Action)(() => _ = new ServiceRequestFile("a", "a", [], "nonsense"))).ThrowsExactly<FormatException>("content type");
        var file = new ServiceRequestFile("a", "b", [1, 2]);
        $"{file.Name} {file.FileName} {file.ContentType} {file.Length}".IsEqualTo("a b application/octet-stream 2", "metadata");
        using var http = Client((message, _) => Reply(message));
        var client = new FetchlyClient(http);
        var request = new ServiceRequest { Route = "https://example.test/" }.WithFile("a", "b", []).WithJsonBody(new { Name = "x" });
        await ((Func<Task>)(() => request.ExecuteAsync(client))).ThrowsExactlyAsync<InvalidOperationException>("JSON with files");
        request.DataObject = null;
        request.WithHeader("content-type", "multipart/form-data");
        await ((Func<Task>)(() => request.ExecuteAsync(client))).ThrowsExactlyAsync<InvalidOperationException>("boundary would be lost");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [SuppressMessage("Reliability", "CA1849:Call async methods when in an async method", Justification = "Verifies the timeout through both execution modes.")]
    public async Task RequestTimeoutIsDistinguishableFromCallerCancellation()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client(async (message, token) =>
        {
            if (message.RequestUri!.AbsolutePath == "/slow")
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            return await Reply(message);
        });
        var client = new FetchlyClient(http);
        var request = new ServiceRequest { Route = "https://example.test/slow", Client = client }.WithTimeout(TimeSpan.FromMilliseconds(50));
        var expired = await ((Func<Task>)(() => request.ExecuteAsync())).ThrowsExactlyAsync<TaskCanceledException>("timeout");
        (expired?.InnerException is TimeoutException).IsEqualTo(true, "timeout cause");
        ((Action)(() => request.Execute())).ThrowsExactly<TaskCanceledException>("synchronous timeout");

        request.Timeout = TimeSpan.FromMinutes(1);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var canceled = await ((Func<Task>)(() => request.ExecuteAsync(cancellation.Token))).ThrowsExactlyAsync<TaskCanceledException>("caller cancellation");
        (canceled?.InnerException is TimeoutException).IsEqualTo(false, "not reported as timeout");

        request.Route = "https://example.test/fast";
        using var response = await request.ExecuteAsync();
        response.IsSuccessStatusCode.IsEqualTo(true, "completes within the limit");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public void TimeoutRejectsInvalidDurationsAndCanBeCleared()
    {
        using var scope = TestLogs.BeginScope();
        var request = new ServiceRequest();
        foreach (var invalid in new[] { TimeSpan.Zero, Timeout.InfiniteTimeSpan, TimeSpan.MaxValue })
        {
            ((Action)(() => request.Timeout = invalid)).ThrowsExactly<ArgumentOutOfRangeException>("invalid timeout");
        }
        request.WithTimeout(TimeSpan.FromSeconds(1)).Timeout = null;
        (request.Timeout is null).IsEqualTo(true, "cleared");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task BuilderHelpersComposeOneRequest()
    {
        using var scope = TestLogs.BeginScope();
        using var http = Client(async (message, token) =>
        {
            message.RequestUri!.Query.IsEqualTo("?tag=a%26b&tag=", "repeated query");
            message.Headers.GetValues("Authorization").Single().IsEqualTo("Bearer second", "last authorization wins");
            (await message.Content!.ReadAsStringAsync(token)).IsEqualTo("{\"Name\":\"x\"}", "JSON body");
            return await Reply(message);
        });
        var request = new ServiceRequest { Route = "https://example.test/", Method = HttpMethod.Post };
        var same = request.WithQuery("tag", "a&b").WithQuery("tag", null).WithJsonBody(new { Name = "x" })
            .WithBasicAuth("usér", "p:w");
        request.Headers["Authorization"].IsEqualTo("Basic " + Convert.ToBase64String("usér:p:w"u8), "UTF-8 basic credentials");
        ReferenceEquals(request, same.WithBearerToken("second")).IsEqualTo(true, "same request returned");
        using var response = await request.ExecuteAsync(new FetchlyClient(http));
        ((Action)(() => request.WithBearerToken(" "))).ThrowsExactly<ArgumentException>("blank token");
        ((Action)(() => request.WithBasicAuth("a:b", ""))).ThrowsExactly<ArgumentException>("colon in user name");
        ((Action)(() => request.WithBasicAuth(null!, ""))).ThrowsExactly<ArgumentNullException>("null user");
        ((Action)(() => request.WithBasicAuth("a", null!))).ThrowsExactly<ArgumentNullException>("null password");
        ((Action)(() => ((ServiceRequest)null!).WithHeader("a", "b"))).ThrowsExactly<ArgumentNullException>("null request");
        scope.Log.ThrowIfFailed();
    }

    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => new(new StubHandler(send));

    private static Task<HttpResponseMessage> Reply(HttpRequestMessage request)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent("{}") });

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
