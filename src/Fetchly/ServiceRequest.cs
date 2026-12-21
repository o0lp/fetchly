using System.Text;
using System.Text.Json;

namespace Fetchly;

/// <summary>Describes a reusable API request without owning an HTTP client.</summary>
public sealed class ServiceRequest
{
    /// <summary>An optional caller-owned client used by request-only execution extensions. An explicit execution argument takes precedence.</summary>
    public FetchlyClient? Client { get; set; }

    /// <summary>The absolute base URL. A relative route may instead use the client's base address.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>The relative route or absolute request URL.</summary>
    public string Route { get; set; } = string.Empty;

    /// <summary>The HTTP method. Defaults to GET.</summary>
    public HttpMethod Method { get; set; } = HttpMethod.Get;

    /// <summary>Query parameters appended to any existing query string.</summary>
    public IDictionary<string, string?> QueryParams { get; } = new Dictionary<string, string?>();

    /// <summary>Request and content headers.</summary>
    public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Additional query and raw-body parameters, applied in order.</summary>
    public IList<ServiceParameter> RequestParameters { get; } = new List<ServiceParameter>();

    /// <summary>Form fields to send as application/x-www-form-urlencoded instead of JSON.</summary>
    public IDictionary<string, string> FormParameters { get; } = new Dictionary<string, string>();

    /// <summary>A raw JSON body. When non-null it takes precedence over <see cref="DataObject"/> and body parameters.</summary>
    public string? Json { get; set; }

    /// <summary>A JSON-serializable body. A string is sent as raw JSON rather than serialized again.</summary>
    public object? DataObject { get; set; }

    /// <summary>Optional JSON serialization settings for the request body.</summary>
    public JsonSerializerOptions? JsonOptions { get; set; }

    /// <summary>Adds parameters to this request.</summary>
    /// <param name="parameters">Parameters to append.</param>
    public void AddParameters(IEnumerable<ServiceParameter> parameters)
    {
#if NET8_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(parameters);
#else
        if (parameters is null)
        {
            throw new ArgumentNullException(nameof(parameters));
        }
#endif

        foreach (var parameter in parameters)
        {
            RequestParameters.Add(parameter);
        }
    }

    /// <summary>Executes the request and returns its raw response.</summary>
    /// <param name="client">The caller-owned Fetchly client.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A response owned by the caller.</returns>
    public async Task<ServiceResponse> ExecuteAsync(FetchlyClient client, CancellationToken cancellationToken = default)
    {
#if NET8_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(client);
#else
        if (client is null)
        {
            throw new ArgumentNullException(nameof(client));
        }
#endif

        var (message, sentBody) = CreateMessage();
        try
        {
            if (FormParameters.Count > 0 && message.Content is not null)
            {
#if NET8_0_OR_GREATER
                sentBody = await message.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
#else
                sentBody = await message.Content.ReadAsStringAsync().ConfigureAwait(false);
#endif
            }
            var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            return new ServiceResponse(response, message, sentBody);
        }
        catch
        {
            message.Dispose();
            throw;
        }
    }

    /// <summary>Executes a request and reads JSON data from successful or conflict responses.</summary>
    /// <typeparam name="T">The response model type.</typeparam>
    /// <param name="client">The caller-owned Fetchly client.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A response and optional deserialized model, owned by the caller.</returns>
    public async Task<ServiceResult<T>> ExecuteAsync<T>(FetchlyClient client, CancellationToken cancellationToken = default)
    {
        var response = await ExecuteAsync(client, cancellationToken).ConfigureAwait(false);
        try
        {
            var data = response.ReadData<T>(JsonOptions);
            return new ServiceResult<T>(response, data);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private (HttpRequestMessage Message, string? SentBody) CreateMessage()
    {
        var query = new List<KeyValuePair<string, string?>>(QueryParams);
        string? parameterBody = null;
        foreach (var parameter in RequestParameters)
        {
            switch (parameter.Type)
            {
                case ServiceParameterType.QueryString:
                    query.Add(new KeyValuePair<string, string?>(parameter.Name, parameter.Value));
                    break;
                case ServiceParameterType.RequestBody:
                    parameterBody = parameter.Value;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(RequestParameters), parameter.Type, "Unsupported parameter type.");
            }
        }

        var uri = BuildUri(query);
        var body = Json ?? parameterBody ?? (DataObject is string text ? text :
            DataObject is null ? null : JsonSerializer.Serialize(DataObject, JsonOptions));
        if (FormParameters.Count > 0 && body is not null)
        {
            throw new InvalidOperationException("Form parameters cannot be combined with a JSON body.");
        }
        var message = new HttpRequestMessage(Method, uri);
        try
        {
            if (FormParameters.Count > 0)
            {
                message.Content = new FormUrlEncodedContent(FormParameters);
            }
            else if (body is not null)
            {
                message.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }
            foreach (var header in Headers)
            {
                if (string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase) && message.Content is not null)
                {
                    message.Content.Headers.Remove("Content-Type");
                }
                if (!message.Headers.TryAddWithoutValidation(header.Key, header.Value)
                    && (message.Content is null || !message.Content.Headers.TryAddWithoutValidation(header.Key, header.Value)))
                {
                    throw new InvalidOperationException($"Header '{header.Key}' cannot be added to this request.");
                }
            }
            return (message, body);
        }
        catch
        {
            message.Dispose();
            throw;
        }
    }

    private Uri BuildUri(IEnumerable<KeyValuePair<string, string?>> query)
    {
        var route = Route ?? throw new InvalidOperationException("Route cannot be null.");
        string address;
        if (Uri.TryCreate(route, UriKind.Absolute, out var absolute) && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
        {
            address = absolute.AbsoluteUri;
        }
        else if (!string.IsNullOrEmpty(BaseUrl))
        {
            if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var baseUri)
                || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException("BaseUrl must be an absolute HTTP or HTTPS URL.");
            }
            var builder = new UriBuilder(baseUri);
            if (!string.IsNullOrEmpty(route))
            {
                builder.Path = builder.Path.TrimEnd('/') + "/";
                builder.Query = string.Empty;
                builder.Fragment = string.Empty;
                address = new Uri(builder.Uri, route.TrimStart('/')).AbsoluteUri;
            }
            else
            {
                address = baseUri.AbsoluteUri;
            }
        }
        else
        {
            address = route;
        }

        var fragmentIndex = address.IndexOf('#');
        var fragment = fragmentIndex < 0 ? string.Empty : address.Substring(fragmentIndex);
        var result = new StringBuilder(fragmentIndex < 0 ? address : address.Substring(0, fragmentIndex));
        foreach (var parameter in query)
        {
            var separator = result.ToString().Split('?').Length > 1 ? (result[result.Length - 1] == '?' || result[result.Length - 1] == '&' ? "" : "&") : "?";
            result.Append(separator).Append(Uri.EscapeDataString(parameter.Key)).Append('=').Append(Uri.EscapeDataString(parameter.Value ?? string.Empty));
        }
        result.Append(fragment);
        return new Uri(result.ToString(), UriKind.RelativeOrAbsolute);
    }
}
