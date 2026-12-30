using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;

namespace Fetchly.Diagnostics;

/// <summary>One request and its response as text for a log or a bug report. Sensitive values are masked when it is created, so it never holds them.</summary>
/// <remarks>Headers, query values, JSON properties, and form fields are masked by name. URL paths and other text in bodies are not, and names are a safety net that cannot know every secret.</remarks>
public sealed class HttpExchange
{
    private const int MaxBodyLength = 4096;
    private static readonly Regex TextType = new("json|xml|javascript|x-www-form-urlencoded|graphql|yaml", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly List<KeyValuePair<string, string>> _requestHeaders;
    private readonly List<KeyValuePair<string, string>> _responseHeaders = [];
    private readonly List<string> _formParts = [];
    private readonly string? _requestBody;
    private readonly bool _isRequestBodyCut;
    private readonly string? _responseBody;

    internal HttpExchange(RequestSnapshot request, HttpRequestMessage message, HttpResponseMessage? response, string? content, TimeSpan elapsed, Exception? error)
    {
        Method = request.Method;
        Address = Redaction.Address(request.Address);
        _requestHeaders = ReadHeaders(message.Headers, message.Content?.Headers);
        _requestBody = DescribeBody(request.Body, message.Content?.Headers);
        _isRequestBodyCut = request.Body?.Length > MaxBodyLength;
        _formParts.AddRange(request.Fields.Select(field => field.Key + "=" + (Redaction.IsSensitiveField(field.Key) ? Redaction.Mask : field.Value)));
        _formParts.AddRange(request.Files.Select(file => file.Name + "=@" + file.FileName + ";type=" + file.ContentType));
        Elapsed = elapsed;
        if (response is not null)
        {
            StatusCode = response.StatusCode;
            ReasonPhrase = response.ReasonPhrase;
            _responseHeaders = ReadHeaders(response.Headers, response.Content?.Headers);
            _responseBody = DescribeBody(content, response.Content?.Headers);
        }
        if (error is not null)
        {
            Error = error.GetType().Name + ": " + error.Message;
        }
    }

    /// <summary>The HTTP method.</summary>
    public string Method { get; }

    /// <summary>The address that was requested, before any redirect, with sensitive query values masked.</summary>
    public string Address { get; }

    /// <summary>The status, or null when no response arrived.</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>The text beside the status, if there was one.</summary>
    public string? ReasonPhrase { get; }

    /// <summary>The time until the response was buffered, or until the request failed.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>The type and message of the exception, or null when a response arrived.</summary>
    public string? Error { get; }

    /// <summary>What happened, without the time, for example <c>500 Internal Server Error</c>.</summary>
    public string Outcome => StatusCode is { } status
        ? (((int)status).ToString(CultureInfo.InvariantCulture) + " " + ReasonPhrase).TrimEnd()
        : "no response (" + Error + ")";

    /// <summary>Writes a curl command that sends the same request from a Unix shell. Replace the masked values before you run it.</summary>
    /// <returns>The command, on several lines.</returns>
    public string ToCurl()
    {
        var text = new StringBuilder("curl");
        // curl chooses GET by itself, and POST for a body.
        if (Method != (_requestBody is null && _formParts.Count == 0 ? "GET" : "POST"))
        {
            text.Append(Method == "HEAD" ? " --head" : " -X " + Method);
        }
        text.Append(' ').Append(Quote(Address));
        foreach (var header in _requestHeaders)
        {
            // curl writes these itself, and a boundary of its own for a form.
            var isGenerated = string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase)
                || (_formParts.Count > 0 && string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase));
            if (!isGenerated)
            {
                text.Append(" \\\n  -H ").Append(Quote(header.Key + ": " + header.Value));
            }
        }
        foreach (var part in _formParts)
        {
            text.Append(" \\\n  -F ").Append(Quote(part));
        }
        if (_requestBody is not null)
        {
            text.Append(" \\\n  --data-raw ").Append(Quote(_requestBody));
        }
        return text.Append(_isRequestBodyCut ? "\n# The body is longer than this and was cut." : string.Empty).ToString();
    }

    /// <summary>Writes the request and the response with their headers and bodies. Each body is limited to 4096 characters.</summary>
    /// <returns>The text, in which <c>&gt;</c> marks what was sent and <c>&lt;</c> what came back.</returns>
    public override string ToString()
    {
        var text = new StringBuilder();
        text.Append("> ").Append(Method).Append(' ').Append(Address).Append('\n');
        Append(text, "> ", _requestHeaders, _requestBody);
        foreach (var part in _formParts)
        {
            text.Append("> ").Append(part).Append('\n');
        }
        text.Append("\n< ").Append(Outcome).AppendFormat(CultureInfo.InvariantCulture, ", after {0:0} ms", Elapsed.TotalMilliseconds).Append('\n');
        Append(text, "< ", _responseHeaders, _responseBody);
        return text.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// Writes a bug report in Markdown that can be pasted into a work item without editing: a title, the command that repeats the request,
    /// the expected and actual results, and the whole exchange.
    /// </summary>
    /// <param name="expected">What should have happened, for example <c>201 Created</c>. By default, a successful status.</param>
    /// <returns>The report.</returns>
    public string ToBugReport(string? expected = null)
    {
        var curl = ToCurl();
        var exchange = ToString();
        var text = new StringBuilder();
        text.Append("# ").Append(Method).Append(' ').Append(Address).Append(": ").Append(OneLine(Outcome)).Append("\n\n");
        text.Append("## Steps to reproduce\n\nSend this request:\n\n");
        AppendBlock(text, "shell", curl);
        text.Append("## Expected result\n\n").Append(expected ?? "A successful status (2xx).").Append("\n\n");
        text.Append("## Actual result\n\n").Append(OneLine(Outcome)).Append("\n\n");
        AppendBlock(text, "text", exchange);
        text.Append("- **Sent:** ").Append((DateTimeOffset.UtcNow - Elapsed).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(" UTC");
        return text.ToString();
    }

    private static string OneLine(string text) => text.Replace("\r", string.Empty).Replace('\n', ' ');

    private static void AppendBlock(StringBuilder text, string language, string content)
    {
        // A fence has to be longer than any row of backticks in its content.
        var fence = "```";
        while (content.Contains(fence))
        {
            fence += "`";
        }
        text.Append(fence).Append(language).Append('\n').Append(content).Append('\n').Append(fence).Append("\n\n");
    }

    private static void Append(StringBuilder text, string prefix, List<KeyValuePair<string, string>> headers, string? body)
    {
        foreach (var header in headers)
        {
            text.Append(prefix).Append(header.Key).Append(": ").Append(header.Value).Append('\n');
        }
        if (!string.IsNullOrEmpty(body))
        {
            text.Append('\n').Append(body).Append('\n');
        }
    }

    private static List<KeyValuePair<string, string>> ReadHeaders(HttpHeaders headers, HttpHeaders? contentHeaders)
        => [.. (contentHeaders is null ? headers : headers.Concat(contentHeaders))
            .Select(header => new KeyValuePair<string, string>(header.Key, Redaction.Header(header.Key, header.Value)))];

    private static string? DescribeBody(string? body, HttpContentHeaders? headers)
    {
        if (string.IsNullOrEmpty(body))
        {
            return null;
        }
        var type = headers?.ContentType?.MediaType;
        if (!IsText(type))
        {
            return "(" + (headers?.ContentLength ?? body!.Length).ToString(CultureInfo.InvariantCulture) + " bytes of " + type + ")";
        }
        var isCut = body!.Length > MaxBodyLength;
        var text = Redaction.Body(isCut ? body.Substring(0, MaxBodyLength) : body);
        return isCut ? text + "... (" + body.Length.ToString(CultureInfo.InvariantCulture) + " characters in total)" : text;
    }

    private static bool IsText(string? type)
        => type is null || type.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
            || TextType.IsMatch(type);

    private static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";
}
