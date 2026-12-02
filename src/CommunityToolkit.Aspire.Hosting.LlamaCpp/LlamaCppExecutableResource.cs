using CommunityToolkit.Aspire.Hosting.LlamaCpp;

namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// A resource that represents a locally installed <c>llama-server</c> executable running in router mode.
/// </summary>
/// <remarks>
/// Use this to run llama.cpp natively on the host (for example Metal on macOS, or a CUDA/Vulkan build on Windows or Linux).
/// The executable is resolved from <c>PATH</c> unless <c>WithExecutablePath</c> is used.
/// </remarks>
/// <param name="name">The name of the resource.</param>
[AspireExport(ExposeProperties = true)]
public class LlamaCppExecutableResource(string name) : ExecutableResource(name, DefaultCommand, string.Empty), ILlamaCppResource
{
    internal const string DefaultCommand = "llama-server";
    internal const string PrimaryEndpointName = "http";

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
    /// </remarks>
    public ReferenceExpression ConnectionStringExpression => LlamaCppResourceExtensions.BuildConnectionString(this, State);

    /// <inheritdoc />
    public ReferenceExpression UriExpression =>
        ReferenceExpression.Create($"{PrimaryEndpoint.Property(EndpointProperty.Scheme)}://{Host}:{Port}");

    /// <inheritdoc />
    IEnumerable<KeyValuePair<string, ReferenceExpression>> IResourceWithConnectionString.GetConnectionProperties() =>
        LlamaCppResourceExtensions.GetConnectionProperties(this, State);
}
