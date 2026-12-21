using System.Net;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Text;
using Fetchly;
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
