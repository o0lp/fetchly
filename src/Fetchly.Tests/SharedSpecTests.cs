using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fetchly.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Softly.Extensions;
using Softly.Logging;

namespace Fetchly.Tests;

/// <summary>Runs the cases in the spec folder, which the Fetchly of every language must pass.</summary>
[TestClass]
public sealed class SharedSpecTests
{
    [TestMethod]
    public async Task EveryAddressIsBuiltAsDescribed()
    {
        using var scope = TestLogs.BeginScope();
        foreach (var item in Cases("addresses"))
        {
            var name = Text(item, "name")!;
            var request = new ServiceRequest { BaseUrl = Text(item, "base"), Route = Text(item, "route")! };
            foreach (var (key, value) in Pairs(item, "path"))
            {
                request.PathParams[key] = value;
            }
            if (item.TryGetProperty("query", out var query))
            {
                request.AddParameters(query.EnumerateArray().Select(pair => new ServiceParameter { Name = pair[0].GetString()!, Value = pair[1].GetString()!, Type = ServiceParameterType.QueryString }));
            }

            var (sent, error) = await Send(request);
            if (item.TryGetProperty("error", out _))
            {
                (error is not null).IsEqualTo(true, name);
                (sent is null).IsEqualTo(true, name + ": nothing sent");
            }
            else
            {
                (sent?.RequestUri?.AbsoluteUri ?? error?.Message).IsEqualTo(Text(item, "address"), name);
            }
        }
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task EveryBodyIsSentAsDescribed()
    {
        using var scope = TestLogs.BeginScope();
        foreach (var item in Cases("bodies"))
        {
            var name = Text(item, "name")!;
            var request = Describe(item, "https://shop.test/x", "POST");
            if (item.TryGetProperty("file", out _))
            {
                request.WithFile("file", "a.txt", [97]);
            }

            string? body = null, type = null;
            var (_, error) = await Send(request, async message =>
            {
                body = message.Content is null ? null : await message.Content.ReadAsStringAsync();
                type = message.Content?.Headers.ContentType?.ToString();
            });
            (error is not null).IsEqualTo(item.TryGetProperty("error", out _), name + ": error");
            body.IsEqualTo(Text(item, "sent"), name + ": body");
            type.IsEqualTo(Text(item, "contentType"), name + ": type");
        }
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task DataIsReadAsDescribed()
    {
        using var scope = TestLogs.BeginScope();
        foreach (var item in Cases("data"))
        {
            using var response = await Execute(new ServiceRequest { Route = "https://shop.test/" }, () => Reply(item));
            (response.ReadData<int[]>() is not null).IsEqualTo(item.GetProperty("hasData").GetBoolean(), item.GetRawText());
        }
        scope.Log.ThrowIfFailed();
    }

    [TestMethod]
    public async Task EveryReportIsWrittenAsDescribed()
    {
        using var scope = TestLogs.BeginScope();
        foreach (var item in Cases("reports"))
        {
            var name = Text(item, "name")!;
            var asked = item.GetProperty("request");
            var request = Describe(asked, Text(asked, "address")!, Text(asked, "method")!);
            if (asked.TryGetProperty("file", out var file))
            {
                request.WithFile(Text(file, "field")!, Text(file, "name")!, [120], Text(file, "type")!);
            }

            using var response = await Execute(request, () => item.TryGetProperty("response", out var answered) ? Reply(answered) : new HttpResponseMessage());
            if (Text(item, "curl") is { } curl)
            {
                response.ToCurl().IsEqualTo(curl, name);
            }
            if (item.TryGetProperty("report", out var report))
            {
                var actual = Regex.Replace(response.ToBugReport(Text(item, "expected")), "after [0-9]+ ms", "after {time} ms");
                actual = Regex.Replace(actual, "[0-9-]{10} [0-9:]{8} UTC", "{date} UTC");
                actual.IsEqualTo(string.Join("\n", report.EnumerateArray().Select(line => line.GetString())), name);
            }
        }
        scope.Log.ThrowIfFailed();
    }

    private static ServiceRequest Describe(JsonElement item, string address, string method)
    {
        var request = new ServiceRequest { Route = address, Method = new HttpMethod(method), Json = Text(item, "body") };
        foreach (var (key, value) in Pairs(item, "headers"))
        {
            request.Headers[key] = value;
        }
        foreach (var (key, value) in Pairs(item, "form"))
        {
            request.FormParameters[key] = value;
        }
        return request;
    }

    private static HttpResponseMessage Reply(JsonElement item)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(Text(item, "body")!));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(Text(item, "type")!);
        var reply = new HttpResponseMessage((HttpStatusCode)item.GetProperty("status").GetInt32()) { Content = content };
        foreach (var (key, value) in Pairs(item, "headers"))
        {
            reply.Headers.Add(key, value);
        }
        return reply;
    }

    private static async Task<(HttpRequestMessage? Sent, Exception? Error)> Send(ServiceRequest request, Func<HttpRequestMessage, Task>? read = null)
    {
        HttpRequestMessage? sent = null;
        try
        {
            using var response = await Execute(request, () => new HttpResponseMessage(), async message =>
            {
                sent = message;
                await (read?.Invoke(message) ?? Task.CompletedTask);
            });
            return (sent, null);
        }
        catch (Exception exception)
        {
            return (sent, exception);
        }
    }

    private static async Task<ServiceResponse> Execute(ServiceRequest request, Func<HttpResponseMessage> reply, Func<HttpRequestMessage, Task>? read = null)
    {
        using var http = new HttpClient(new StubHandler(reply, read));
        return await request.ExecuteAsync(new FetchlyClient(http));
    }

    private static JsonElement[] Cases(string name)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, "spec", name + ".json");
            if (File.Exists(path))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                return [.. document.RootElement.EnumerateArray().Select(item => item.Clone())];
            }
        }
        throw new FileNotFoundException($"spec/{name}.json was not found above {AppContext.BaseDirectory}.");
    }

    private static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static IEnumerable<(string Key, string Value)> Pairs(JsonElement item, string name)
        => item.TryGetProperty(name, out var values) ? values.EnumerateObject().Select(pair => (pair.Name, pair.Value.GetString()!)) : [];

    private sealed class StubHandler(Func<HttpResponseMessage> reply, Func<HttpRequestMessage, Task>? read) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (read is not null)
            {
                await read(request);
            }
            return reply();
        }
    }
}
