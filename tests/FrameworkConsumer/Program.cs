using System.Net;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Text;
using Fetchly;
using Fetchly.Extensions;
using Softly.Extensions;
using Softly.Logging;

using var scope = TestLogs.BeginScope();
var framework = (TargetFrameworkAttribute)Attribute.GetCustomAttribute(typeof(FetchlyClient).Assembly, typeof(TargetFrameworkAttribute))!;
framework.FrameworkName.IsEqualTo(".NETStandard,Version=v2.0", "package asset");

using var http = new HttpClient(new Handler()) { BaseAddress = new Uri("https://example.test/") };
var client = new FetchlyClient(http);
var request = new ServiceRequest { Route = "items", Client = client };
using (var result = request.Execute<Model>())
{
    result.Response.HttpStatusCode.IsEqualTo(HttpStatusCode.Conflict, "typed status");
    result.Data!.Name.IsEqualTo("answer", "typed data");
}
using (var message = new HttpRequestMessage(HttpMethod.Get, "items"))
using (var response = client.Send(message))
{
    response.StatusCode.IsEqualTo(HttpStatusCode.Conflict, "low-level status");
    response.Content.IsEqualTo("{\"Name\":\"answer\"}", "low-level content");
}
var upload = new ServiceRequest { Route = "items/{id}", Method = HttpMethod.Post, Client = client }
    .WithPathParam("id", "a/b")
    .WithBearerToken("hidden")
    .WithFile("file", "a.bin", [1, 2, 3])
    .WithTimeout(TimeSpan.FromSeconds(30));
using (var response = upload.Execute())
{
    var report = response.ToDiagnosticString();
    report.ContainsText("POST https://example.test/items/a%2Fb returned 409", "diagnostic summary");
    report.ContainsText("> Authorization: [REDACTED]", "diagnostic redaction");
    response.ReadBytes().Length.IsEqualTo(17, "undecoded body");
}
using (var emptyHttp = new HttpClient(new EmptyHandler()))
using (var response = new ServiceRequest { Route = "https://example.test/", Client = new FetchlyClient(emptyHttp) }.Execute<Model>())
{
    response.Response.Content.IsEqualTo(string.Empty, "handler without content");
    response.Response.ReadBytes().Length.IsEqualTo(0, "handler without bytes");
}
scope.Log.ThrowIfFailed();
Console.WriteLine("Framework consumer passed using " + framework.FrameworkName);

internal sealed class Model
{
    public string? Name { get; set; }
}

internal sealed class Handler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            RequestMessage = request,
            Content = new StringContent("{\"Name\":\"answer\"}", Encoding.UTF8, "application/json")
        });
}

internal sealed class EmptyHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request });
}
