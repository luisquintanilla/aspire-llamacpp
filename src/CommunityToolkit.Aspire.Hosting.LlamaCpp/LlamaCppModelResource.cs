using System.Data.Common;

namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// A model served by a llama.cpp router (<see cref="ILlamaCppResource"/>).
/// </summary>
/// <remarks>
/// Each model becomes a section in the router's models preset; the section name is <see cref="ServedModelName"/>,
/// which clients send as the OpenAI <c>model</c>. The connection string is the server's connection string plus
/// <c>;Model=&lt;served name&gt;</c>, so consumers that reference the model don't depend on how models are grouped into servers.
/// The model shares its server's lifetime and reports healthy once the router lists it as <c>loaded</c>.
/// </remarks>
/// <param name="name">The name of the resource.</param>
/// <param name="model">The Hugging Face repository, file path, or URL of the model.</param>
/// <param name="source">Where the model is loaded from.</param>
/// <param name="parent">The parent llama.cpp server.</param>
[AspireExport(ExposeProperties = true)]
public class LlamaCppModelResource(string name, string model, LlamaCppModelSource source, ILlamaCppResource parent) :
    Resource(name), IResourceWithParent<ILlamaCppResource>, IResourceWithConnectionString
{
    private string? _servedModelName;

    /// <summary>
    /// Gets the parent llama.cpp server.
    /// </summary>
    public ILlamaCppResource Parent { get; } = parent ?? throw new ArgumentNullException(nameof(parent));

    /// <summary>
    /// Gets the Hugging Face repository (<c>user/repo[:quant]</c>), file path, or URL of the model.
    /// </summary>
    public string Model { get; } = ValidateModel(model);

    /// <summary>
    /// Gets where the model is loaded from.
    /// </summary>
    public LlamaCppModelSource Source { get; } = source;

    /// <summary>
    /// Gets a value indicating whether the model is served for embeddings (<c>embeddings = true</c>).
    /// </summary>
    public bool IsEmbeddingModel { get; internal set; }

    /// <summary>
    /// Gets the model name that clients send as the OpenAI <c>model</c>. Defaults to the resource name.
    /// </summary>
    public string ServedModelName
    {
        get => _servedModelName ?? Name;
        internal set => _servedModelName = value;
    }

    /// <summary>
    /// Gets the per-model preset options, keyed by llama-server argument name without leading dashes.
    /// </summary>
    internal SortedDictionary<string, string> Options { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the model path inside the server (container or host) for <see cref="LlamaCppModelSource.File"/> models.
    /// </summary>
    internal string? ServerModelPath { get; set; }

    /// <summary>
    /// Gets the connection string expression: the server connection string followed by <c>;Model=&lt;served name&gt;</c>.
    /// </summary>
    public ReferenceExpression ConnectionStringExpression
    {
        get
        {
            var model = new DbConnectionStringBuilder { ["Model"] = ServedModelName };
            return ReferenceExpression.Create($"{Parent};{model.ConnectionString}");
        }
    }

    /// <inheritdoc />
    IEnumerable<KeyValuePair<string, ReferenceExpression>> IResourceWithConnectionString.GetConnectionProperties() =>
        Parent.CombineProperties([new("Model", ReferenceExpression.Create($"{ServedModelName}"))]);

    private static string ValidateModel(string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        return model;
    }
}
