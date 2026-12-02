using Aspire.Hosting.ApplicationModel;

namespace CommunityToolkit.Aspire.Hosting.LlamaCpp;

/// <summary>
/// Router configuration shared by the container and executable llama.cpp resources.
/// </summary>
/// <remarks>
/// Every option is stored here and read by callbacks registered once when the server is added,
/// so calling a configuration method again replaces the value instead of appending arguments.
/// </remarks>
internal sealed class LlamaCppServerState
{
    public List<LlamaCppModelResource> Models { get; } = [];

    public SortedDictionary<string, string> GlobalOptions { get; } = new(StringComparer.Ordinal);

    public ParameterResource? ApiKey { get; set; }

    public ParameterResource? HuggingFaceToken { get; set; }

    public bool WebUIEnabled { get; set; } = true;

    public LlamaCppGpuBackend? GpuBackend { get; set; }

    public LlamaCppModelResource? FindByServedName(string servedName) =>
        Models.FirstOrDefault(m => string.Equals(m.ServedModelName, servedName, StringComparison.Ordinal));
}

internal static class LlamaCppResourceExtensions
{
    public static LlamaCppServerState GetState(ILlamaCppResource resource) => resource switch
    {
        LlamaCppResource container => container.State,
        LlamaCppExecutableResource executable => executable.State,
        _ => throw new NotSupportedException($"Unsupported llama.cpp resource type '{resource.GetType().FullName}'."),
    };

    public static ReferenceExpression BuildConnectionString(ILlamaCppResource resource, LlamaCppServerState state)
    {
        var builder = new ReferenceExpressionBuilder();
        builder.Append($"Endpoint={resource.PrimaryEndpoint.Property(EndpointProperty.Scheme)}://{resource.Host}:{resource.Port}");
        if (state.ApiKey is not null)
        {
            builder.Append($";Key={state.ApiKey}");
        }

        return builder.Build();
    }

    public static IEnumerable<KeyValuePair<string, ReferenceExpression>> GetConnectionProperties(ILlamaCppResource resource, LlamaCppServerState state)
    {
        yield return new("Host", ReferenceExpression.Create($"{resource.Host}"));
        yield return new("Port", ReferenceExpression.Create($"{resource.Port}"));
        yield return new("Uri", resource.UriExpression);
        if (state.ApiKey is not null)
        {
            yield return new("Key", ReferenceExpression.Create($"{state.ApiKey}"));
        }
    }
}
