using System.Net;
using System.Text;
using Fetchly.Diagnostics;
using Fetchly.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.Tests;

[TestClass]
public sealed class BugReportTests
{
    [TestMethod]
    public async Task AReportHasTheCommandTheResultsAndTheExchangeWithoutSecrets()
    {
        using var scope = TestLogs.BeginScope();
        var request = new ServiceRequest
        {
            BaseUrl = "https://user:hidden@shop.test/api",
            Route = "orders?api_key=hidden&page=2",
            Method = HttpMethod.Post,
            Json = "{\"item\":\"Greg's chair\",\"code\":\"A1\",\"cardToken\": \"hid\\\"den\",\"password\":12345}"
        }.WithBearerToken("hidden").WithHeader("X-Trace", "7");
        using var response = await Execute(request, message =>
        {
            var reply = Reply(HttpStatusCode.InternalServerError, "{\"error\":\"no stock ```\",\"access_token\":\"hidden\"}", "application/json");
            reply.Headers.Add("Set-Cookie", "id=hidden");
            return reply;
        });

        var report = response.ToBugReport("201 Created");

        report.StartsWithText("# POST https://shop.test/api/orders?api_key=[REDACTED]&page=2: 500 Internal Server Error\n", "title");
        report.ContainsText("""
            curl 'https://shop.test/api/orders?api_key=[REDACTED]&page=2' \
              -H 'Authorization: [REDACTED]' \
              -H 'X-Trace: 7' \
              -H 'Content-Type: application/json; charset=utf-8' \
              --data-raw '{"item":"Greg'\''s chair","code":"A1","cardToken": "[REDACTED]","password":"[REDACTED]"}'
            """.Replace("\r", string.Empty, StringComparison.Ordinal), "command");
        report.ContainsText("## Expected result\n\n201 Created\n", "expected");
        report.ContainsText("## Actual result\n\n500 Internal Server Error\n\n````text\n> POST https://shop.test", "actual, in a fence that the body cannot end");
        report.ContainsText("< Set-Cookie: [REDACTED]", "response header");
        report.ContainsText("{\"error\":\"no stock ```\",\"access_token\":\"[REDACTED]\"}", "response body");
        report.Contains("hidden", StringComparison.Ordinal).IsEqualTo(false, "no secret");
        report.Contains("12345", StringComparison.Ordinal).IsEqualTo(false, "no numeric secret");
        response.ToBugReport().ContainsText("A successful status (2xx).", "default expectation");
        ((Action)(() => ((ServiceResponse)null!).ToBugReport())).ThrowsExactly<ArgumentNullException>("null response");
        ((Action)(() => ((ServiceResponse)null!).ToCurl())).ThrowsExactly<ArgumentNullException>("null response for curl");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task CommandsCoverMethodsFormsAndUploads()
    {
        using var scope = TestLogs.BeginScope();
        async Task<string> Curl(ServiceRequest request)
        {
            request.BaseUrl = "https://shop.test";
            using var response = await Execute(request, _ => Reply(HttpStatusCode.OK, "", "text/plain"));
            return response.ToCurl();
        }

        (await Curl(new ServiceRequest { Route = "a" })).IsEqualTo("curl 'https://shop.test/a'", "GET");
        (await Curl(new ServiceRequest { Route = "a", Method = HttpMethod.Delete })).IsEqualTo("curl -X DELETE 'https://shop.test/a'", "DELETE");
        (await Curl(new ServiceRequest { Route = "a", Method = HttpMethod.Head })).IsEqualTo("curl --head 'https://shop.test/a'", "HEAD");
        (await Curl(new ServiceRequest { Route = "a", Method = HttpMethod.Post }.WithFormField("name", "a b").WithFormField("password", "hidden")))
            .ContainsText("--data-raw 'name=a+b&password=[REDACTED]'", "form");
        (await Curl(new ServiceRequest { Route = "a", Method = HttpMethod.Post }.WithFormField("title", "Report").WithFormField("token", "hidden").WithFile("file", "r.pdf", [1, 2], "application/pdf")))
            .IsEqualTo("curl 'https://shop.test/a' \\\n  -F 'title=Report' \\\n  -F 'token=[REDACTED]' \\\n  -F 'file=@r.pdf;type=application/pdf'", "upload");
        var cut = await Curl(new ServiceRequest { Route = "a", Method = HttpMethod.Post, Json = "\"" + new string('x', 5000) + "\"" });
        cut.EndsWithText("# The body is longer than this and was cut.", "a cut body is not a silent difference");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ASecretAtTheCutAndBinaryContentStayOut()
    {
        using var scope = TestLogs.BeginScope();
        var body = "{\"a\":\"" + new string('x', 4070) + "\",\"token\":\"hidden-secret\"}";
        using var text = await Execute(new ServiceRequest { Route = "https://shop.test/" }, _ => Reply(HttpStatusCode.OK, body, "application/json"));
        text.ToBugReport().Contains("hid", StringComparison.Ordinal).IsEqualTo(false, "a value that is cut in the middle");
        using var image = await Execute(new ServiceRequest { Route = "https://shop.test/" }, _ => Reply(HttpStatusCode.OK, "PNG...", "image/png"));
        image.ToBugReport().ContainsText("(6 bytes of image/png)", "binary body");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    [DataRow("""{"tokens":["a","b]"],"id":1}""", """{"tokens":"[REDACTED]","id":1}""")]
    [DataRow("""{"password":{"value":"x","old":[{"value":"y\"}"}]},"id":1}""", """{"password":"[REDACTED]","id":1}""")]
    [DataRow("""{"user":{"secret" : [1, 2],"name":"n"}}""", """{"user":{"secret" : "[REDACTED]","name":"n"}}""")]
    [DataRow("""[{"token":"a","items":[1]},{"token":["b"]}]""", """[{"token":"[REDACTED]","items":[1]},{"token":"[REDACTED]"}]""")]
    [DataRow("""{"id":1,"credentials":{"user":"a","pin":"12""", """{"id":1,"credentials":"[REDACTED]""")]
    [DataRow("""{"token":null,"token_required":true}""", """{"token":null,"token_required":true}""")]
    public async Task ASensitiveListOrObjectIsMaskedAsAWhole(string body, string expected)
    {
        using var scope = TestLogs.BeginScope();
        using var response = await Execute(new ServiceRequest { Route = "https://shop.test/" }, _ => Reply(HttpStatusCode.OK, body, "application/json"));
        response.ToBugReport().ContainsText("\n\n" + expected, body);
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task AFailedSetupCallThrowsTheReport()
    {
        using var scope = TestLogs.BeginScope();
        using var passed = await Execute(new ServiceRequest { Route = "https://shop.test/" }, _ => Reply(HttpStatusCode.Created, "", "text/plain"));
        ReferenceEquals(passed, passed.EnsureSuccessWithReport()).IsEqualTo(true, "chainable");
        using var failed = await Execute(new ServiceRequest { Route = "https://shop.test/users" }, _ => Reply(HttpStatusCode.Conflict, "taken", "text/plain"));
        var message = ((Action)(() => failed.EnsureSuccessWithReport())).ThrowsExactly<HttpRequestException>("failure")!.Message;
        message.StartsWithText("GET https://shop.test/users returned 409 Conflict in ", "first line");
        message.ContainsText("\n\n# GET https://shop.test/users: 409 Conflict\n", "report");
        message.ContainsText("\ntaken\n", "body");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task ARecordingSeesEveryRequestOfItsOwnFlow()
    {
        using var scope = TestLogs.BeginScope();
        var outer = new List<string>();
        var inner = new List<string>();
        using var http = new HttpClient(new StubHandler(message =>
        {
            // What a redirect does to the message.
            message.RequestUri = new Uri("https://other.test/");
            return Reply(HttpStatusCode.OK, "", "text/plain");
        }))
        { BaseAddress = new Uri("https://shop.test/api/") };
        var client = new FetchlyClient(http);
        Task<ServiceResponse> Send(string route) => new ServiceRequest { Route = route }.ExecuteAsync(client);

        (await Send("before")).Dispose();
        using (ExchangeRecorder.Start(exchange => outer.Add(exchange.Address + " " + exchange.Outcome)))
        {
            (await Send("one")).Dispose();
            var recording = ExchangeRecorder.Start(exchange => inner.Add(exchange.Address));
            (await Send("two")).Dispose();
            await Task.Run(recording.Dispose);
            using var message = new HttpRequestMessage(HttpMethod.Post, "three") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            (await client.SendAsync(message)).Dispose();
            using var empty = new HttpRequestMessage();
            (await client.SendAsync(empty)).Dispose();
        }
        (await Send("after")).Dispose();

        string.Join("|", outer).IsEqualTo("https://shop.test/api/one 200 OK|https://shop.test/api/three 200 OK|https://shop.test/api/ 200 OK", "outer recording");
        string.Join("|", inner).IsEqualTo("https://shop.test/api/two", "inner recording");
        ((Action)(() => ExchangeRecorder.Start(null!))).ThrowsExactly<ArgumentNullException>("null callback");
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task RequestsWithoutAResponseAreRecordedAndStillThrow()
    {
        using var scope = TestLogs.BeginScope();
        var exchanges = new List<HttpExchange>();
        using var http = new HttpClient(new StubHandler(_ => throw new HttpRequestException("connection refused")));
        using var slow = new HttpClient(new SlowHandler());
        using var recording = ExchangeRecorder.Start(exchanges.Add);

        await ((Func<Task>)(() => new ServiceRequest { Route = "https://shop.test/" }.ExecuteAsync(new FetchlyClient(http)))).ThrowsExactlyAsync<HttpRequestException>("service request");
        await ((Func<Task>)(async () =>
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, "https://shop.test/");
            await new FetchlyClient(http).SendAsync(message);
        })).ThrowsExactlyAsync<HttpRequestException>("message");
        await ((Func<Task>)(() => new ServiceRequest { Route = "https://shop.test/", Timeout = TimeSpan.FromMilliseconds(20) }.ExecuteAsync(new FetchlyClient(slow)))).ThrowsExactlyAsync<TaskCanceledException>("timeout");

        exchanges.Count.IsEqualTo(3, "recorded");
        exchanges[0].Outcome.IsEqualTo("no response (HttpRequestException: connection refused)", "outcome");
        (exchanges[1].StatusCode is null).IsEqualTo(true, "no status");
        exchanges[2].Error!.ContainsText("its timeout of 0.02 seconds elapsed", "timeout");
        exchanges[0].ToBugReport().ContainsText("## Actual result\n\nno response (HttpRequestException: connection refused)\n", "report without a response");
        scope.Log.ThrowIfFailed();
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string body, string type)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, type) };

    private static async Task<ServiceResponse> Execute(ServiceRequest request, Func<HttpRequestMessage, HttpResponseMessage> reply)
    {
        using var http = new HttpClient(new StubHandler(reply));
        return await request.ExecuteAsync(new FetchlyClient(http));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage();
        }
    }
}
