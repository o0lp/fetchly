using System.Text;

namespace Fetchly.Extensions;

/// <summary>Optional chainable helpers that configure and return the same <see cref="ServiceRequest"/>.</summary>
public static class ServiceRequestBuilderExtensions
{
    /// <summary>Sets a header, replacing an existing value.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="name">The header name.</param>
    /// <param name="value">The header value.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithHeader(this ServiceRequest request, string name, string value)
    {
        Require(request).Headers[name] = value;
        return request;
    }

    /// <summary>Sets a bearer token in the Authorization header.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="token">The token, without the scheme.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithBearerToken(this ServiceRequest request, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("A bearer token is required.", nameof(token));
        }
        return request.WithHeader("Authorization", "Bearer " + token);
    }

    /// <summary>Sets UTF-8 encoded basic credentials in the Authorization header.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="userName">The user name, which cannot contain a colon.</param>
    /// <param name="password">The password.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithBasicAuth(this ServiceRequest request, string userName, string password)
    {
        var user = userName ?? throw new ArgumentNullException(nameof(userName));
        var secret = password ?? throw new ArgumentNullException(nameof(password));
        if (user.Split(':').Length > 1)
        {
            throw new ArgumentException("A basic authentication user name cannot contain a colon.", nameof(userName));
        }
        return request.WithHeader("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + secret)));
    }

    /// <summary>Appends a query parameter. Repeat a name to send several values.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="name">The unescaped query name.</param>
    /// <param name="value">The unescaped query value.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithQuery(this ServiceRequest request, string name, string? value)
    {
        Require(request).RequestParameters.Add(new ServiceParameter { Name = name, Value = value, Type = ServiceParameterType.QueryString });
        return request;
    }

    /// <summary>Sets the value for a <c>{name}</c> placeholder in the route.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="name">The placeholder name, without braces.</param>
    /// <param name="value">The unescaped value.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithPathParam(this ServiceRequest request, string name, string value)
    {
        Require(request).PathParams[name] = value;
        return request;
    }

    /// <summary>Sets the object to serialize as the JSON body. The HTTP method is not changed.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="body">The body. A string is sent as raw JSON.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithJsonBody(this ServiceRequest request, object body)
    {
        Require(request).DataObject = body;
        return request;
    }

    /// <summary>Sets a form field.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="name">The field name.</param>
    /// <param name="value">The unescaped field value.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithFormField(this ServiceRequest request, string name, string value)
    {
        Require(request).FormParameters[name] = value;
        return request;
    }

    /// <summary>Adds an in-memory file, making the request a multipart/form-data upload.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="name">The form field name.</param>
    /// <param name="fileName">The file name reported to the server.</param>
    /// <param name="content">The file content.</param>
    /// <param name="contentType">The media type of the file.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithFile(this ServiceRequest request, string name, string fileName, byte[] content, string contentType = "application/octet-stream")
    {
        Require(request).Files.Add(new ServiceRequestFile(name, fileName, content, contentType));
        return request;
    }

    /// <summary>Sets the time limit for one execution.</summary>
    /// <param name="request">The request to configure.</param>
    /// <param name="timeout">A positive duration.</param>
    /// <returns>The same request.</returns>
    public static ServiceRequest WithTimeout(this ServiceRequest request, TimeSpan timeout)
    {
        Require(request).Timeout = timeout;
        return request;
    }

    private static ServiceRequest Require(ServiceRequest request) => request ?? throw new ArgumentNullException(nameof(request));
}
