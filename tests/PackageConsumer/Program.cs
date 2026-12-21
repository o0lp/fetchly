using System.Net;
using System.Runtime.Versioning;
using System.Text;
using Fetchly;
using Softly.Extensions;
using Softly.Logging;

using var scope = TestLogs.BeginScope();
typeof(FetchlyClient).Assembly.GetCustomAttributes(typeof(TargetFrameworkAttribute), false)
    .Cast<TargetFrameworkAttribute>().Single().FrameworkName.IsEqualTo(args[0], "loaded asset");
typeof(FetchlyClient).Assembly.GetName().Version!.Major.IsEqualTo(int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture), "loaded version");
using var http = new HttpClient(new Handler()) { BaseAddress = new Uri("https://example.test/") };
var client = new FetchlyClient(http);
var request = new ServiceRequest { Route = "items", Client = client };
await ((Func<Task>)(() => request.ExecuteAsync(default!))).ThrowsExactlyAsync<ArgumentNullException>("default selects explicit client");
await ((Func<Task>)(() => request.ExecuteAsync<Model>(default!))).ThrowsExactlyAsync<ArgumentNullException>("typed default selects explicit client");
using (var result = await request.ExecuteAsync<Model>(client: client, cancellationToken: default))
{
    result.Data!.Name.IsEqualTo("answer", "explicit typed data");
    result.Response.HttpStatusCode.IsEqualTo(HttpStatusCode.Conflict, "conflict preserved");
}
using (var response = await request.ExecuteAsync(cancellationToken: default))
{
    response.Content.IsEqualTo("{\"name\":\"answer\"}", "request-only raw body");
}
using (var message = new HttpRequestMessage(HttpMethod.Get, "items"))
using (var response = await client.SendAsync(request: message, cancellationToken: default))
{
    response.ReadJson<Model>(new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.Name
        .IsEqualTo("answer", "low-level data");
}
CheckSync(client);
scope.Log.ThrowIfFailed();

static void CheckSync(FetchlyClient client)
{
    using var message = new HttpRequestMessage(HttpMethod.Get, "items");
    using var response = client.Send(request: message, cancellationToken: default);
    response.StatusCode.IsEqualTo(HttpStatusCode.Conflict, "sync low-level call");
}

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
            Content = new StringContent("{\"name\":\"answer\"}", Encoding.UTF8, "application/json")
        });
}
