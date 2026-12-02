using CommunityToolkit.Aspire.Hosting.LlamaCpp;

namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// A resource that represents a <see href="https://github.com/ggml-org/llama.cpp/tree/master/tools/server">llama.cpp server</see>
/// container running in router mode.
/// </summary>
/// <param name="name">The name for the resource.</param>
[AspireExport(ExposeProperties = true)]
public class LlamaCppResource(string name) : ContainerResource(name), ILlamaCppResource
{
    /// <summary>
    /// The name of the HTTP endpoint that exposes the llama.cpp API.
    /// </summary>
    internal const string PrimaryEndpointName = "http";

    /// <summary>
    /// The HTTP port inside the llama.cpp container.
    /// </summary>
    internal const int DefaultContainerPort = 8080;

    /// <summary>
    /// The directory inside the container that holds the generated models preset.
    /// </summary>
    internal const string PresetDirectory = "/presets";

    /// <summary>
    /// The directory inside the container used as <c>LLAMA_CACHE</c> for downloaded models.
    /// </summary>
    internal const string CacheDirectory = "/models";

    /// <summary>
    /// The directory inside the container where model files from the host are mounted.
    /// </summary>
    internal const string HostModelsDirectory = "/mnt/models";

    private EndpointReference? _primaryEndpoint;

    internal LlamaCppServerState State { get; } = new();

    /// <inheritdoc />
    public EndpointReference PrimaryEndpoint => _primaryEndpoint ??= new(this, PrimaryEndpointName);

    /// <inheritdoc />
    public EndpointReferenceExpression Host => PrimaryEndpoint.Property(EndpointProperty.Host);

    /// <inheritdoc />
    public EndpointReferenceExpression Port => PrimaryEndpoint.Property(EndpointProperty.Port);

    /// <inheritdoc />
    public IReadOnlyList<LlamaCppModelResource> Models => State.Models;

    /// <summary>
    /// Gets the connection string expression for the llama.cpp server.
    /// </summary>
    /// <remarks>
    /// The format is <c>Endpoint=http://host:port</c>, followed by <c>;Key=...</c> when an API key is configured.
    /// The OpenAI-compatible API is served under the <c>/v1</c> path of this endpoint.
    /// </remarks>
    public ReferenceExpression ConnectionStringExpression => LlamaCppResourceExtensions.BuildConnectionString(this, State);

    /// <inheritdoc />
    public ReferenceExpression UriExpression =>
        ReferenceExpression.Create($"{PrimaryEndpoint.Property(EndpointProperty.Scheme)}://{Host}:{Port}");

    /// <inheritdoc />
    IEnumerable<KeyValuePair<string, ReferenceExpression>> IResourceWithConnectionString.GetConnectionProperties() =>
        LlamaCppResourceExtensions.GetConnectionProperties(this, State);
}
