namespace Fetchly.Diagnostics;

/// <summary>Tells a test which requests Fetchly sent, so that they can be part of its log or its bug report. Nothing is recorded unless a test asks for it.</summary>
public static class ExchangeRecorder
{
    private static readonly AsyncLocal<Recording?> Current = new();

    /// <summary>Calls <paramref name="onExchange"/> after each request that this test sends with Fetchly, whether or not a response arrived.</summary>
    /// <remarks>
    /// This covers the current asynchronous flow and everything that it starts, so tests that run in parallel do not see each other's requests.
    /// The callback runs before the response is returned. It can run on several threads when a test sends requests in parallel, and an exception from it reaches the test.
    /// </remarks>
    /// <param name="onExchange">Receives the exchange, in which sensitive values are masked.</param>
    /// <returns>Stops the recording when disposed. An outer recording continues then.</returns>
    public static IDisposable Start(Action<HttpExchange> onExchange)
        => Current.Value = new Recording(onExchange ?? throw new ArgumentNullException(nameof(onExchange)), Current.Value);

    internal static bool IsActive => Find() is not null;

    internal static void Record(RequestSnapshot request, HttpRequestMessage message, HttpResponseMessage? response, string? content, TimeSpan elapsed, Exception? error)
        => Find()?.OnExchange(new HttpExchange(request, message, response, content, elapsed, error));

    // A recording can be disposed in another asynchronous flow than the one that sends the next request.
    private static Recording? Find()
    {
        var recording = Current.Value;
        while (recording is { IsStopped: true })
        {
            recording = recording.Outer;
        }
        return recording;
    }

    private sealed class Recording(Action<HttpExchange> onExchange, Recording? outer) : IDisposable
    {
        public Action<HttpExchange> OnExchange { get; } = onExchange;

        public Recording? Outer { get; } = outer;

        public bool IsStopped { get; private set; }

        public void Dispose()
        {
            IsStopped = true;
            if (ReferenceEquals(Current.Value, this))
            {
                Current.Value = Outer;
            }
        }
    }
}
