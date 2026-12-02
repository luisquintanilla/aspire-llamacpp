using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using System.Globalization;
using System.Text;

namespace CommunityToolkit.Aspire.Hosting.LlamaCpp;

/// <summary>
/// Generates the llama-server <c>--models-preset</c> INI file from the model resources of a server.
/// </summary>
internal static class LlamaCppPresetWriter
{
    public const string FileName = "models.ini";

    public static string Write(ILlamaCppResource server, LlamaCppServerState state)
    {
        if (state.Models.Count == 0)
        {
            throw new DistributedApplicationException(
                $"The llama.cpp resource '{server.Name}' has no models. Add at least one model with AddModel before starting or publishing.");
        }

        var sb = new StringBuilder();
        sb.Append("version = 1\n");

        if (state.GlobalOptions.Count > 0)
        {
            sb.Append("\n[*]\n");
            foreach (var (key, value) in state.GlobalOptions)
            {
                AppendOption(sb, server.Name, key, value);
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in state.Models)
        {
            var section = model.ServedModelName;
            ValidateToken(server.Name, section, "model name");
            if (!seen.Add(section))
            {
                throw new DistributedApplicationException(
                    $"The llama.cpp resource '{server.Name}' has more than one model named '{section}'. Use WithServedModelName to give each model a unique name.");
            }

            sb.Append('\n').Append('[').Append(section).Append("]\n");
            switch (model.Source)
            {
                case LlamaCppModelSource.HuggingFace:
                    AppendOption(sb, server.Name, "hf-repo", model.Model);
                    break;
                case LlamaCppModelSource.File:
                    AppendOption(sb, server.Name, "model", model.ServerModelPath ?? model.Model);
                    break;
                case LlamaCppModelSource.Url:
                    AppendOption(sb, server.Name, "model-url", model.Model);
                    break;
            }

            AppendOption(sb, server.Name, "load-on-startup", "true");
            if (model.IsEmbeddingModel)
            {
                AppendOption(sb, server.Name, "embeddings", "true");
            }

            foreach (var (key, value) in model.Options)
            {
                AppendOption(sb, server.Name, key, value);
            }
        }

        return sb.ToString();
    }

    public static string FormatValue(object value) => value switch
    {
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    internal static void ValidateToken(string serverName, string value, string what)
    {
        if (value.AsSpan().IndexOfAny("\r\n[]") >= 0 || string.IsNullOrWhiteSpace(value))
        {
            throw new DistributedApplicationException(
                $"The {what} '{value}' on llama.cpp resource '{serverName}' can't be empty or contain line breaks or square brackets.");
        }
    }

    private static void AppendOption(StringBuilder sb, string serverName, string key, string value)
    {
        ValidateToken(serverName, key, "preset option name");
        if (key.Contains('=') || value.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            throw new DistributedApplicationException(
                $"The preset option '{key}' on llama.cpp resource '{serverName}' has an invalid name or a value with line breaks.");
        }

        sb.Append(key).Append(" = ").Append(value).Append('\n');
    }
}
