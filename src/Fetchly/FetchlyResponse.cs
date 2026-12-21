using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Fetchly;

/// <summary>A buffered HTTP response. Dispose it when finished.</summary>
public sealed class FetchlyResponse : IDisposable
{
    internal FetchlyResponse(HttpResponseMessage response, string content, TimeSpan elapsed)
    {
        Message = response;
        Content = content;
        Elapsed = elapsed;
    }

    /// <summary>The owned underlying HTTP response, including content headers.</summary>
    public HttpResponseMessage Message { get; }

    /// <summary>The HTTP status code, including non-success codes.</summary>
    public HttpStatusCode StatusCode => Message.StatusCode;

    /// <summary>Whether the status is in the successful 2xx range.</summary>
    public bool IsSuccessStatusCode => Message.IsSuccessStatusCode;

    /// <summary>The decoded response body, including error bodies.</summary>
    public string Content { get; }

    /// <summary>The response headers. Content headers are available through <see cref="Message"/>.</summary>
    public HttpResponseHeaders Headers => Message.Headers;

    /// <summary>The final request URI, if provided by the HTTP handler.</summary>
    public Uri? FinalUri => Message.RequestMessage?.RequestUri;

    /// <summary>Elapsed time through receipt and buffering of the response.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>Deserializes the response body as JSON, regardless of HTTP status.</summary>
    /// <typeparam name="T">The type to deserialize.</typeparam>
    /// <param name="options">Optional JSON serializer settings.</param>
    /// <returns>The deserialized value, or null for a JSON null.</returns>
    public T? ReadJson<T>(JsonSerializerOptions? options = null)
    {
        return JsonSerializer.Deserialize<T>(Content, options);
    }

    /// <summary>Disposes the owned HTTP response.</summary>
    public void Dispose()
    {
        Message.Dispose();
    }
}
