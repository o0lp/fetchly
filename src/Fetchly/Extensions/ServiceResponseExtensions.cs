using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Fetchly.Extensions;

/// <summary>Optional helpers for inspecting and reporting a <see cref="ServiceResponse"/>.</summary>
public static class ServiceResponseExtensions
{
    private const string Redacted = "[REDACTED]";
    private const int MaxBodyLength = 4096;
    private static readonly JsonSerializerOptions DefaultJsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly Regex SensitiveName = new(
        "auth|cookie|token|secret|password|passwd|pwd|key|signature|credential|session|jwt|^(sig|code|sid)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex QueryPair = new("(?<=[?&])(?<name>[^=&]*)=[^&]*", RegexOptions.CultureInvariant);

    /// <summary>Deserializes the body whatever the status or media type, for example to assert on an error payload.</summary>
    /// <typeparam name="T">The response model type.</typeparam>
    /// <param name="response">The response to read.</param>
    /// <param name="options">Optional JSON settings. Property names are matched case-insensitively by default.</param>
    /// <returns>The deserialized value, or null for a JSON null.</returns>
    /// <exception cref="JsonException">The body is empty or is not valid JSON for <typeparamref name="T"/>.</exception>
    public static T? ReadJson<T>(this ServiceResponse response, JsonSerializerOptions? options = null)
        => Require(response).RawResponse.ReadJson<T>(options ?? DefaultJsonOptions);

    /// <summary>Reads the buffered body as bytes, for example to check a downloaded file.</summary>
    /// <param name="response">The response to read.</param>
    /// <returns>A copy of the undecoded body.</returns>
    public static byte[] ReadBytes(this ServiceResponse response)
        // The body is already buffered, so this completes synchronously.
        => Require(response).RawResponse.Message.Content?.ReadAsByteArrayAsync().GetAwaiter().GetResult() ?? [];

    /// <summary>Finds a response or content header by its case-insensitive name.</summary>
    /// <param name="response">The response to inspect.</param>
    /// <param name="name">The header name.</param>
    /// <returns>The value, with several values joined by a comma and space, or null when the header is absent.</returns>
    public static string? GetHeader(this ServiceResponse response, string name)
    {
        var message = Require(response).RawResponse.Message;
        foreach (var header in AllHeaders(message.Headers, message.Content?.Headers))
        {
            if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return string.Join(", ", header.Value);
            }
        }
        return null;
    }

    /// <summary>Throws when the status is not 2xx. Useful for setup calls whose failure should stop a test.</summary>
    /// <param name="response">The response to check. It is not disposed on failure.</param>
    /// <returns>The same response.</returns>
    /// <exception cref="HttpRequestException">The status is not successful. The message contains the method, redacted URL and status, but no body.</exception>
    public static ServiceResponse EnsureSuccess(this ServiceResponse response)
    {
        if (Require(response).IsSuccessStatusCode)
        {
            return response;
        }
        var text = Summarize(response);
#if NET8_0_OR_GREATER
        throw new HttpRequestException(text, null, response.HttpStatusCode);
#else
        throw new HttpRequestException(text);
#endif
    }

    /// <summary>Formats the exchange for a test report, redacting values whose header or query name looks sensitive.</summary>
    /// <remarks>Redaction is by name only. Bodies and URL paths are never redacted, so include bodies only when they are safe to record.</remarks>
    /// <param name="response">The response to describe.</param>
    /// <param name="includeBodies">Whether to include the sent and received bodies, each limited to 4096 characters.</param>
    /// <returns>A multi-line description.</returns>
    public static string ToDiagnosticString(this ServiceResponse response, bool includeBodies = false)
    {
        var text = new StringBuilder(Summarize(Require(response))).Append('\n');
        var message = response.RawResponse.Message;
        var request = message.RequestMessage ?? response.Request;
        AppendHeaders(text, "> ", AllHeaders(request.Headers, request.Content?.Headers));
        if (includeBodies)
        {
            AppendBody(text, "> ", response.SentBody);
        }
        AppendHeaders(text, "< ", AllHeaders(message.Headers, message.Content?.Headers));
        if (includeBodies)
        {
            AppendBody(text, "< ", response.Content);
        }
        return text.ToString();
    }

    private static string Summarize(ServiceResponse response)
    {
        var message = response.RawResponse.Message;
        var request = message.RequestMessage ?? response.Request;
        return string.Format(CultureInfo.InvariantCulture, "{0} {1} returned {2} {3} in {4:0} ms",
            request.Method, RedactAddress(request.RequestUri?.OriginalString), (int)message.StatusCode, message.ReasonPhrase, response.ExecutionTime.TotalMilliseconds);
    }

    // User information and fragments are left out: both can carry credentials.
    private static string RedactAddress(string? address)
    {
        if (address is null)
        {
            return "(unknown URL)";
        }
        // A rooted path parses as an absolute file URI on Unix, so the scheme matters here.
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? RedactQuery(uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.UriEscaped))
            : RedactQuery(address.Split('#')[0]);
    }

    private static string RedactQuery(string address)
        => QueryPair.Replace(address, pair => IsSensitive(Uri.UnescapeDataString(pair.Groups["name"].Value))
            ? pair.Groups["name"].Value + "=" + Redacted
            : pair.Value);

    private static bool IsSensitive(string name) => SensitiveName.IsMatch(name);

    private static void AppendHeaders(StringBuilder text, string prefix, IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers)
    {
        foreach (var header in headers)
        {
            var value = IsSensitive(header.Key) ? Redacted
                : string.Equals(header.Key, "Location", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(header.Key, "Referer", StringComparison.OrdinalIgnoreCase) ? RedactAddress(string.Join(", ", header.Value))
                : string.Join(", ", header.Value);
            text.Append(prefix).Append(header.Key).Append(": ").Append(value).Append('\n');
        }
    }

    private static void AppendBody(StringBuilder text, string prefix, string? body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return;
        }
        text.Append(prefix).Append('\n').Append(prefix);
        text.Append(body, 0, Math.Min(body!.Length, MaxBodyLength));
        if (body.Length > MaxBodyLength)
        {
            text.Append("... (").Append(body.Length).Append(" characters in total)");
        }
        text.Append('\n');
    }

    private static IEnumerable<KeyValuePair<string, IEnumerable<string>>> AllHeaders(HttpHeaders headers, HttpHeaders? contentHeaders)
        => contentHeaders is null ? headers : headers.Concat(contentHeaders);

    private static ServiceResponse Require(ServiceResponse response) => response ?? throw new ArgumentNullException(nameof(response));
}
