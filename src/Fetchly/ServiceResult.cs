namespace Fetchly;

/// <summary>A service response and its deserialized data.</summary>
/// <typeparam name="T">The response model type.</typeparam>
public sealed class ServiceResult<T> : IDisposable
{
    internal ServiceResult(ServiceResponse response, T? data)
    {
        Response = response;
        Data = data;
    }

    /// <summary>The raw service response.</summary>
    public ServiceResponse Response { get; }

    /// <summary>The deserialized response data, or default if not applicable.</summary>
    public T? Data { get; }

    /// <summary>Disposes the response and its request.</summary>
    public void Dispose()
    {
        Response.Dispose();
    }
}
