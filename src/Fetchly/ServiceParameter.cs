namespace Fetchly;

/// <summary>The supported types of additional request parameters.</summary>
public enum ServiceParameterType
{
    /// <summary>A query-string name and value.</summary>
    QueryString,
    /// <summary>A raw JSON request body; the last body parameter wins.</summary>
    RequestBody
}

/// <summary>An additional query-string or request-body parameter.</summary>
public sealed class ServiceParameter
{
    /// <summary>The query name, or a descriptive name for a body parameter.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The parameter value.</summary>
    public string? Value { get; set; }

    /// <summary>The parameter kind.</summary>
    public ServiceParameterType Type { get; set; }
}
