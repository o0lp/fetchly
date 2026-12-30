namespace Fetchly.Diagnostics;

/// <summary>What a request was before it was sent. A redirect changes the message itself.</summary>
internal sealed class RequestSnapshot(HttpMethod method, string? address, string? body)
{
    public string Method { get; } = method.Method;

    public string? Address { get; } = address;

    public string? Body { get; set; } = body;

    /// <summary>The fields beside the uploaded files. A form without files is in <see cref="Body"/>.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Fields { get; set; } = [];

    public IReadOnlyList<ServiceRequestFile> Files { get; set; } = [];
}
