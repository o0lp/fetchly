using System.Net;
using System.Text;
using System.Text.Json;
using Fetchly.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.Tests;

[TestClass]
public sealed class ServiceResponseExtensionsTests
{
    [TestMethod]
    public async Task ErrorPayloadsHeadersAndBytesCanBeRead()
    {
        using var scope = TestLogs.BeginScope();
        using var response = await Execute(new ServiceRequest { Route = "https://example.test/" }, message =>
        {
            var reply = new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                RequestMessage = message,
                Content = new StringContent("{\"title\":\"é\"}", Encoding.UTF8, "application/problem+json")
            };
            reply.Headers.Add("X-Many", ["one", "two"]);
            return reply;
        });
        (response.ReadData<Problem>() is null).IsEqualTo(true, "typed data still skips errors");
        response.ReadJson<Problem>()!.Title.IsEqualTo("é", "error payload");
        response.ReadJson<Problem>(new JsonSerializerOptions())!.Title.IsEqualTo(null, "explicit options are case-sensitive");
        Encoding.UTF8.GetString(response.ReadBytes()).IsEqualTo(response.Content, "undecoded body");
        response.GetHeader("x-many").IsEqualTo("one, two", "joined response header");
        response.GetHeader("content-type").IsEqualTo("application/problem+json; charset=utf-8", "content header");
        response.GetHeader("X-Absent").IsEqualTo(null, "absent header");
        ((Action)(() => ((ServiceResponse)null!).ReadBytes())).ThrowsExactly<ArgumentNullException>("null response");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task EnsureSuccessReturnsTheResponseOrThrowsARedactedSummary()
    {
        using var scope = TestLogs.BeginScope();
        using var passed = await Execute(new ServiceRequest { Route = "https://example.test/" }, message => new HttpResponseMessage(HttpStatusCode.Created) { RequestMessage = message });
        ReferenceEquals(passed, passed.EnsureSuccess()).IsEqualTo(true, "chainable");

        using var failed = await Execute(new ServiceRequest { Route = "https://user:pw@example.test/a?page=2&api_key=hidden#access_token=hidden", Method = HttpMethod.Delete },
            message => new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = message, Content = new StringContent("hidden") });
        var error = ((Action)(() => failed.EnsureSuccess())).ThrowsExactly<HttpRequestException>("failure");
        error!.Message.ContainsText("DELETE https://example.test/a?page=2&api_key=[REDACTED] returned 404 Not Found in ", "summary");
        error.Message.Contains("hidden", StringComparison.Ordinal).IsEqualTo(false, "no secrets or body");
        failed.Content.IsEqualTo("hidden", "still readable after failure");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [DataRow("/next?token=hidden&page=2#access_token=hidden", "/next?token=[REDACTED]&page=2")]
    [DataRow("https://u:hidden@other.test/next?token=hidden&page=2#hidden", "https://other.test/next?token=[REDACTED]&page=2")]
    public async Task DiagnosticsRedactSensitiveValuesAndOmitBodiesByDefault(string location, string expectedLocation)
    {
        using var scope = TestLogs.BeginScope();
        var request = new ServiceRequest { Route = "https://example.test/login?code=hidden", Method = HttpMethod.Post, Json = "{\"sent\":1}" }
            .WithBearerToken("hidden").WithHeader("X-Api-Key", "hidden").WithHeader("X-Trace", "visible");
        using var response = await Execute(request, message =>
        {
            var reply = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = message, Content = new StringContent(new string('r', 5000)) };
            reply.Headers.Add("Set-Cookie", "id=hidden");
            reply.Headers.TryAddWithoutValidation("Location", location);
            return reply;
        });
        var text = response.ToDiagnosticString();
        text.Contains("hidden", StringComparison.Ordinal).IsEqualTo(false, "no secrets");
        text.Contains("sent", StringComparison.Ordinal).IsEqualTo(false, "no request body");
        text.ContainsText("> X-Trace: visible\n", "ordinary header");
        text.ContainsText("> Authorization: [REDACTED]\n", "authorization");
        text.ContainsText("< Set-Cookie: [REDACTED]\n", "cookie");
        text.ContainsText($"< Location: {expectedLocation}\n", "redirect target");
        var full = response.ToDiagnosticString(includeBodies: true);
        full.ContainsText("> {\"sent\":1}\n", "request body");
        full.ContainsText("r... (5000 characters in total)\n", "truncated body");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task DiagnosticsFallBackToTheOriginalRequest()
    {
        using var scope = TestLogs.BeginScope();
        using var response = await Execute(new ServiceRequest { Route = "https://example.test/a" }, _ => new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = null });
        response.ToDiagnosticString(true).ContainsText("GET https://example.test/a returned 200 OK", "handler without request metadata");
        scope.Log.ThrowIfFailed();
    }

    private static async Task<ServiceResponse> Execute(ServiceRequest request, Func<HttpRequestMessage, HttpResponseMessage> reply)
    {
        // The buffered response stays readable after its client is disposed.
        using var http = new HttpClient(new StubHandler(reply));
        return await request.ExecuteAsync(new FetchlyClient(http));
    }

    private sealed class Problem
    {
        public string? Title { get; set; }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
    }
}
