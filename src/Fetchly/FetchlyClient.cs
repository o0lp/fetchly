using System.Diagnostics;
using Fetchly.Diagnostics;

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

        if (!ExchangeRecorder.IsActive)
        {
            return await SendWithoutRecordingAsync(request, cancellationToken).ConfigureAwait(false);
        }

        // Only content that is already in memory can be read without changing what is sent.
        var body = request.Content is StringContent or FormUrlEncodedContent ? await ReadAsync(request.Content).ConfigureAwait(false) : null;
        var snapshot = new RequestSnapshot(request.Method, Resolve(request.RequestUri), body);
        var timer = Stopwatch.StartNew();
        FetchlyResponse response;
        try
        {
            response = await SendWithoutRecordingAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            ExchangeRecorder.Record(snapshot, request, null, null, timer.Elapsed, exception);
            throw;
        }
        Record(snapshot, request, response);
        return response;
    }

#if NET8_0_OR_GREATER
    private static Task<string> ReadAsync(HttpContent content) => content.ReadAsStringAsync(CancellationToken.None);
#else
    private static Task<string> ReadAsync(HttpContent content) => content.ReadAsStringAsync();
#endif

    internal static void Record(RequestSnapshot snapshot, HttpRequestMessage request, FetchlyResponse response)
    {
        try
        {
            ExchangeRecorder.Record(snapshot, request, response.Message, response.Content, response.Elapsed, null);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    internal string? Resolve(Uri? address)
    {
        if (_client.BaseAddress is not { } root || address is { IsAbsoluteUri: true })
        {
            return address?.OriginalString;
        }
        return address is null ? root.AbsoluteUri : Uri.TryCreate(root, address, out var resolved) ? resolved.AbsoluteUri : address.OriginalString;
    }

    internal async Task<FetchlyResponse> SendWithoutRecordingAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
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
