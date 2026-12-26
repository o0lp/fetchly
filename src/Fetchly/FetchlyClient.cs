using System.Diagnostics;

namespace Fetchly;

/// <summary>Executes HTTP requests using a caller-owned client.</summary>
public sealed class FetchlyClient
{
    private readonly HttpClient _client;

    /// <summary>Creates a request executor. The caller retains ownership of <paramref name="client"/>.</summary>
    /// <param name="client">The HTTP client to use, including its handler and configuration.</param>
    public FetchlyClient(HttpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <summary>Blocks until a request completes and its response body is buffered. Prefer asynchronous execution in asynchronous code.</summary>
    /// <param name="request">A request which has not previously been sent.</param>
    /// <param name="cancellationToken">A token that cancels the request and response buffering.</param>
    /// <returns>A response owned by the caller, including non-success HTTP responses.</returns>
    public FetchlyResponse Send(HttpRequestMessage request, CancellationToken cancellationToken = default)
        => SendAsync(request, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Sends a request, buffering its response body before returning.</summary>
    /// <param name="request">A request which has not previously been sent.</param>
    /// <param name="cancellationToken">A token that cancels the request and response buffering.</param>
    /// <returns>A response owned by the caller, including non-success HTTP responses.</returns>
    public async Task<FetchlyResponse> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
#if NET8_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(request);
#else
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }
#endif

        var timer = Stopwatch.StartNew();
        var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        try
        {
#if NET8_0_OR_GREATER
            var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
            // .NET Framework leaves Content null when a handler does not set it.
            var content = response.Content is null ? string.Empty : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
            timer.Stop();
            return new FetchlyResponse(response, content, timer.Elapsed);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}
