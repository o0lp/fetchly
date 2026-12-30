using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Fetchly.Diagnostics;

namespace Fetchly.Extensions;

/// <summary>Optional helpers for inspecting and reporting a <see cref="ServiceResponse"/>.</summary>
public static class ServiceResponseExtensions
{
    private const int MaxBodyLength = 4096;
    private static readonly JsonSerializerOptions DefaultJsonOptions = new() { PropertyNameCaseInsensitive = true };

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

    /// <summary>
    /// Writes a bug report in Markdown that can be pasted into a work item without editing: a title, a curl command that repeats the request,
    /// the expected and actual results, and the whole exchange with sensitive values masked by name.
    /// </summary>
    /// <remarks>It contains both bodies, each limited to 4096 characters. JSON properties and form fields in them are masked by name, other text is not.</remarks>
    /// <param name="response">The response to report.</param>
    /// <param name="expected">What should have happened, for example <c>201 Created</c>. By default, a successful status.</param>
    /// <returns>The report.</returns>
    public static string ToBugReport(this ServiceResponse response, string? expected = null) => ToExchange(Require(response)).ToBugReport(expected);

    /// <summary>Writes a curl command that sends the same request from a Unix shell, with sensitive values masked by name.</summary>
    /// <param name="response">The response to the request.</param>
    /// <returns>The command, on several lines.</returns>
    public static string ToCurl(this ServiceResponse response) => ToExchange(Require(response)).ToCurl();

    /// <summary>Throws when the status is not 2xx, with a bug report as the message. Use it for setup calls, so that the build output says what to report.</summary>
    /// <remarks>Unlike <see cref="EnsureSuccess"/>, the message contains both bodies. See <see cref="ToBugReport"/> for what is masked.</remarks>
    /// <param name="response">The response to check. It is not disposed on failure.</param>
    /// <returns>The same response.</returns>
    /// <exception cref="HttpRequestException">The status is not successful.</exception>
    public static ServiceResponse EnsureSuccessWithReport(this ServiceResponse response)
    {
        if (Require(response).IsSuccessStatusCode)
        {
            return response;
        }
        var text = Summarize(response) + "\n\n" + response.ToBugReport();
#if NET8_0_OR_GREATER
        throw new HttpRequestException(text, null, response.HttpStatusCode);
#else
        throw new HttpRequestException(text);
#endif
    }

    private static HttpExchange ToExchange(ServiceResponse response)
        => new(response.Snapshot, response.Request, response.RawResponse.Message, response.Content, response.ExecutionTime, null);

    private static string Summarize(ServiceResponse response)
    {
        var message = response.RawResponse.Message;
        var request = message.RequestMessage ?? response.Request;
        return string.Format(CultureInfo.InvariantCulture, "{0} {1} returned {2} {3} in {4:0} ms",
            request.Method, Redaction.Address(request.RequestUri?.OriginalString), (int)message.StatusCode, message.ReasonPhrase, response.ExecutionTime.TotalMilliseconds);
    }

    private static void AppendHeaders(StringBuilder text, string prefix, IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers)
    {
        foreach (var header in headers)
        {
            var value = Redaction.Header(header.Key, header.Value);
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
