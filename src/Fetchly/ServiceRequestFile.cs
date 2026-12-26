using System.Net.Http.Headers;

namespace Fetchly;

/// <summary>An in-memory file sent as one multipart/form-data part. It can be reused by later executions.</summary>
public sealed class ServiceRequestFile
{
    private readonly byte[] _content;

    /// <summary>Creates a file part.</summary>
    /// <param name="name">The form field name.</param>
    /// <param name="fileName">The file name reported to the server.</param>
    /// <param name="content">The file content. It is not copied, so do not modify it while a request is executing.</param>
    /// <param name="contentType">The media type of the file.</param>
    /// <exception cref="ArgumentException">A name is empty.</exception>
    /// <exception cref="FormatException"><paramref name="contentType"/> is not a valid media type.</exception>
    public ServiceRequestFile(string name, string fileName, byte[] content, string contentType = "application/octet-stream")
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("A form field name is required.", nameof(name));
        }
        if (string.IsNullOrEmpty(fileName))
        {
            throw new ArgumentException("A file name is required.", nameof(fileName));
        }
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _ = MediaTypeHeaderValue.Parse(contentType);
        Name = name;
        FileName = fileName;
        ContentType = contentType;
    }

    /// <summary>The form field name.</summary>
    public string Name { get; }

    /// <summary>The file name reported to the server.</summary>
    public string FileName { get; }

    /// <summary>The media type of the file.</summary>
    public string ContentType { get; }

    /// <summary>The content length in bytes.</summary>
    public int Length => _content.Length;

    internal static MultipartFormDataContent CreateContent(IEnumerable<KeyValuePair<string, string>> fields, IEnumerable<ServiceRequestFile> files)
    {
        var boundary = "fetchly-" + Guid.NewGuid().ToString("N");
        var content = new MultipartFormDataContent(boundary);
        // .NET quotes the boundary by default, which some servers reject.
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/form-data; boundary=" + boundary);
        foreach (var field in fields)
        {
            var part = new StringContent(field.Value ?? string.Empty);
            part.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = Quote(field.Key) };
            content.Add(part);
        }
        foreach (var file in files)
        {
            var part = new ByteArrayContent(file._content);
            part.Headers.ContentType = MediaTypeHeaderValue.Parse(file.ContentType);
            var disposition = new ContentDispositionHeaderValue("form-data") { Name = Quote(file.Name), FileName = Quote(file.FileName) };
            if (file.FileName.Any(character => character > 127))
            {
                disposition.FileNameStar = file.FileName;
            }
            part.Headers.ContentDisposition = disposition;
            content.Add(part);
        }
        return content;
    }

    // Quoting and percent-encoding follow the WHATWG form-data rules used by browsers.
    private static string Quote(string value)
        => "\"" + value.Replace("\r", "%0D").Replace("\n", "%0A").Replace("\"", "%22") + "\"";
}
