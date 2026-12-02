namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// A llama.cpp server (<c>llama-server</c>) running in router mode, either as a container or as a local executable.
/// </summary>
/// <remarks>
/// Models are added as child resources with <c>AddModel</c>; each model becomes a section in the router's
/// <c>--models-preset</c> file. Reference the model resource, not the server, from consuming projects.
/// </remarks>
[AspireExport(ExposeProperties = true)]
public interface ILlamaCppResource : IResourceWithConnectionString, IResourceWithEndpoints, IResourceWithEnvironment, IResourceWithArgs
{
    /// <summary>
    /// Gets the primary HTTP endpoint that exposes the OpenAI-compatible API.
    /// </summary>
    EndpointReference PrimaryEndpoint { get; }

    /// <summary>
    /// Gets the host endpoint reference for this resource.
    /// </summary>
    EndpointReferenceExpression Host { get; }

    /// <summary>
    /// Gets the port endpoint reference for this resource.
    /// </summary>
    EndpointReferenceExpression Port { get; }

    /// <summary>
    /// Gets the URI expression for the server.
    /// </summary>
    ReferenceExpression UriExpression { get; }

    /// <summary>
    /// Gets the models served by this server, in the order they were added.
    /// </summary>
    IReadOnlyList<LlamaCppModelResource> Models { get; }
}
