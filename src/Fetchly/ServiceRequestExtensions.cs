namespace Fetchly;

/// <summary>Executes service requests with their configured client or a shared default transport.</summary>
public static class ServiceRequestExtensions
{
    private static readonly Lazy<FetchlyClient> DefaultClient = new(CreateDefaultClient);

    /// <summary>Blocks until execution completes using the request's client or the shared default transport. Prefer asynchronous execution in asynchronous code.</summary>
    /// <param name="request">The request to execute.</param>
    /// <param name="cancellationToken">A token that cancels execution and response buffering.</param>
    /// <returns>A response owned by the caller.</returns>
    public static ServiceResponse Execute(this ServiceRequest request, CancellationToken cancellationToken = default)
        => request.ExecuteAsync(cancellationToken).GetAwaiter().GetResult();

    /// <summary>Blocks until execution and JSON reading complete using the request's client or the shared default transport.</summary>
    /// <typeparam name="T">The response model type.</typeparam>
    /// <param name="request">The request to execute.</param>
    /// <param name="cancellationToken">A token that cancels execution and response buffering.</param>
    /// <returns>A response and optional model owned by the caller.</returns>
    public static ServiceResult<T> Execute<T>(this ServiceRequest request, CancellationToken cancellationToken = default)
        => request.ExecuteAsync<T>(cancellationToken).GetAwaiter().GetResult();

    /// <summary>Blocks until execution completes using an explicit caller-owned client.</summary>
    /// <param name="request">The request to execute.</param>
    /// <param name="client">The caller-owned client, overriding the request's client.</param>
    /// <param name="cancellationToken">A token that cancels execution and response buffering.</param>
    /// <returns>A response owned by the caller.</returns>
    public static ServiceResponse Execute(this ServiceRequest request, FetchlyClient client, CancellationToken cancellationToken = default)
    {
#if NET8_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(request);
#else
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }
#endif

        return request.ExecuteAsync(client, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>Blocks until execution and JSON reading complete using an explicit caller-owned client.</summary>
    /// <typeparam name="T">The response model type.</typeparam>
    /// <param name="request">The request to execute.</param>
    /// <param name="client">The caller-owned client, overriding the request's client.</param>
    /// <param name="cancellationToken">A token that cancels execution and response buffering.</param>
    /// <returns>A response and optional model owned by the caller.</returns>
    public static ServiceResult<T> Execute<T>(this ServiceRequest request, FetchlyClient client, CancellationToken cancellationToken = default)
    {
#if NET8_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(request);
#else
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }
#endif

        return request.ExecuteAsync<T>(client, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>Executes a request using <see cref="ServiceRequest.Client"/> or the shared default client.</summary>
    /// <param name="request">The request to execute.</param>
    /// <param name="cancellationToken">A token that cancels execution and response buffering.</param>
    /// <returns>A response owned by the caller. Dispose it when finished.</returns>
    public static Task<ServiceResponse> ExecuteAsync(this ServiceRequest request, CancellationToken cancellationToken = default)
    {
#if NET8_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(request);
#else
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }
#endif

        return request.ExecuteAsync(request.Client ?? DefaultClient.Value, cancellationToken);
    }

    /// <summary>Executes a request and reads JSON using its configured client or the shared default client.</summary>
    /// <typeparam name="T">The response model type.</typeparam>
    /// <param name="request">The request to execute.</param>
    /// <param name="cancellationToken">A token that cancels execution and response buffering.</param>
    /// <returns>A response and optional model owned by the caller. Dispose the result when finished.</returns>
    public static Task<ServiceResult<T>> ExecuteAsync<T>(this ServiceRequest request, CancellationToken cancellationToken = default)
    {
#if NET8_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(request);
#else
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }
#endif

        return request.ExecuteAsync<T>(request.Client ?? DefaultClient.Value, cancellationToken);
    }

    private static FetchlyClient CreateDefaultClient()
    {
#if NET8_0_OR_GREATER
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };
#else
        var handler = new HttpClientHandler { UseCookies = false };
#endif
        return new FetchlyClient(new HttpClient(handler));
    }
}
