using CommunityToolkit.Aspire.Hosting.LlamaCpp;

namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// A resource that represents a locally installed llama.cpp server (<c>llama-server</c>, or <c>llama serve</c> from llama.app) running in router mode.
/// </summary>
/// <remarks>
/// Use this to run llama.cpp natively on the host (for example Metal on macOS, or a CUDA/Vulkan build on Windows or Linux).
/// The executable is resolved when the app starts: the path set with <c>WithExecutablePath</c>, otherwise <c>llama-server</c>
/// from <c>PATH</c>, otherwise the <c>llama</c> CLI from <c>PATH</c> (run as <c>llama serve</c>).
/// </remarks>
/// <param name="name">The name of the resource.</param>
[AspireExport(ExposeProperties = true)]
public class LlamaCppExecutableResource(string name) : ExecutableResource(name, DefaultCommand, string.Empty), ILlamaCppResource
{
    internal const string DefaultCommand = "llama-server";
    internal const string PrimaryEndpointName = "http";

    private EndpointReference? _primaryEndpoint;

    internal LlamaCppServerState State { get; } = new();

    /// <summary>Gets or sets the command set with <c>WithExecutablePath</c>, which skips <c>PATH</c> resolution.</summary>
    internal string? ExplicitCommand { get; set; }

    /// <summary>Gets or sets a value indicating whether the command is the <c>llama</c> CLI, which needs the <c>serve</c> subcommand.</summary>
    internal bool UseServeSubcommand { get; set; }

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
