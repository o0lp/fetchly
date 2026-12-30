using System.Text;
using System.Text.RegularExpressions;

namespace Fetchly.Diagnostics;

/// <summary>Masks values whose name looks sensitive.</summary>
internal static class Redaction
{
    public const string Mask = "[REDACTED]";
    private const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex SensitiveName = new("auth|cookie|token|secret|password|passwd|pwd|key|signature|credential|session|jwt|^(sig|code|sid)$", Flags);
    private static readonly Regex QueryPair = new("(?<=[?&])(?<name>[^=&]*)=[^&]*", RegexOptions.CultureInvariant);

    // Bodies have fields such as "author" and "code" that a report needs, so fewer names count there.
    private static readonly Regex SensitiveField = new("token|secret|password|passwd|pwd|credential|api[_-]?key|private[_-]?key|authorization|cookie|^(jwt|pw|session[_-]?id|cvv|cvc)$", Flags);

    // The end of a value can be missing, because a long body is cut before it is masked. A list or an object is masked as a whole:
    // up to the bracket that closes it, or to the end of the body when there is none.
    private static readonly Regex JsonProperty = new("\"(?<name>[^\"\\\\]*)\"(?<colon>\\s*:\\s*)(?<value>\"(?:[^\"\\\\]|\\\\.)*(?:\"|\\\\?$)|-?[0-9][0-9.eE+-]*|(?<nested>[\\[{]))", RegexOptions.CultureInvariant);
    private static readonly Regex FormPair = new("(?<=^|&)(?<name>[^=&\\s{}<>\"]+)=[^&\\s]*", RegexOptions.CultureInvariant);

    public static bool IsSensitive(string name) => SensitiveName.IsMatch(name);

    public static bool IsSensitiveField(string name) => SensitiveField.IsMatch(name);

    // User information and fragments are left out: both can carry credentials.
    public static string Address(string? address)
    {
        if (address is null)
        {
            return "(unknown URL)";
        }
        // A rooted path parses as an absolute file URI on Unix, so the scheme matters here.
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? Query(uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.UriEscaped))
            : Query(address.Split('#')[0]);
    }

    public static string Header(string name, IEnumerable<string> values)
    {
        var value = string.Join(", ", values);
        return IsSensitive(name) ? Mask
            : string.Equals(name, "Location", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Referer", StringComparison.OrdinalIgnoreCase) ? Address(value)
            : value;
    }

    public static string Body(string body)
    {
        body = Json(body);
        return FormPair.Replace(body, match => IsSensitiveField(Uri.UnescapeDataString(match.Groups["name"].Value))
            ? match.Groups["name"].Value + "=" + Mask
            : match.Value);
    }

    private static string Json(string body)
    {
        var text = new StringBuilder();
        var position = 0;
        for (var match = JsonProperty.Match(body); match.Success; match = JsonProperty.Match(body, match.Index + match.Length))
        {
            if (match.Index < position || !IsSensitiveField(match.Groups["name"].Value))
            {
                continue;
            }
            var value = match.Groups["value"];
            text.Append(body, position, value.Index - position).Append('"').Append(Mask).Append('"');
            position = match.Groups["nested"].Success ? EndOfNested(body, value.Index) : value.Index + value.Length;
        }
        return text.Append(body, position, body.Length - position).ToString();
    }

    private static int EndOfNested(string body, int start)
    {
        var depth = 0;
        var isText = false;
        for (var index = start; index < body.Length; index++)
        {
            var character = body[index];
            if (isText)
            {
                // The character after a backslash never ends the text.
                index += character == '\\' ? 1 : 0;
                isText = character != '"';
            }
            else if (character == '"')
            {
                isText = true;
            }
            else if (character is '[' or '{')
            {
                depth++;
            }
            else if (character is ']' or '}' && --depth == 0)
            {
                return index + 1;
            }
        }
        return body.Length;
    }

    private static string Query(string address)
        => QueryPair.Replace(address, pair => IsSensitive(Uri.UnescapeDataString(pair.Groups["name"].Value))
            ? pair.Groups["name"].Value + "=" + Mask
            : pair.Value);
}
