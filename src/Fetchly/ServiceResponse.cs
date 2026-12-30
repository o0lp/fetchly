using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fetchly.Diagnostics;

namespace Fetchly;

/// <summary>A service response and the request used to produce it.</summary>
public sealed class ServiceResponse : IDisposable
{
    private static readonly JsonSerializerOptions DefaultJsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal ServiceResponse(FetchlyResponse response, HttpRequestMessage request, RequestSnapshot snapshot)
    {
        RawResponse = response;
        Request = request;
        Snapshot = snapshot;
        SentBody = snapshot.Body;
    }

    internal HttpRequestMessage Request { get; }

    internal RequestSnapshot Snapshot { get; }

    /// <summary>The underlying response.</summary>
    public FetchlyResponse RawResponse { get; }
    /// <summary>The status code, including HTTP errors.</summary>
    public HttpStatusCode HttpStatusCode => RawResponse.StatusCode;
    /// <summary>Whether the HTTP status is successful.</summary>
    public bool IsSuccessStatusCode => RawResponse.IsSuccessStatusCode;
    /// <summary>The decoded response body.</summary>
    public string Content => RawResponse.Content;
    /// <summary>The final URI after redirects, when available.</summary>
    public Uri? FinalUri => RawResponse.FinalUri;
    /// <summary>The elapsed request time.</summary>
    public TimeSpan ExecutionTime => RawResponse.Elapsed;
    /// <summary>Response headers.</summary>
    public HttpResponseHeaders Headers => RawResponse.Headers;
    /// <summary>The exact JSON or URL-encoded form body sent, or null for a file upload or when no body was sent.</summary>
    public string? SentBody { get; }

    /// <summary>Deserializes the body on success or HTTP 409, returning default for empty, HTML, plain text, or PDF content.</summary>
    /// <typeparam name="T">The response model type.</typeparam>
    /// <param name="options">Optional JSON settings.</param>
    /// <returns>The response data or default when it is not applicable.</returns>
    public T? ReadData<T>(JsonSerializerOptions? options = null)
    {
        var mediaType = RawResponse.Message.Content?.Headers.ContentType?.MediaType;
        if ((!IsSuccessStatusCode && HttpStatusCode != HttpStatusCode.Conflict)
            || string.IsNullOrWhiteSpace(Content)
            || string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "text/plain", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            return default;
        }
        return RawResponse.ReadJson<T>(options ?? DefaultJsonOptions);
    }

    /// <summary>Disposes the response and its request.</summary>
    public void Dispose()
    {
        RawResponse.Dispose();
        Request.Dispose();
    }
}
