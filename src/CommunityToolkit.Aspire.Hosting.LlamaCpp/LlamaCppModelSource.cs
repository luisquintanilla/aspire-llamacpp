namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// Where a llama.cpp model is loaded from.
/// </summary>
public enum LlamaCppModelSource
{
    /// <summary>
    /// A Hugging Face repository, optionally with a quantization tag (<c>user/repo[:quant]</c>), passed as <c>hf-repo</c>.
    /// </summary>
    HuggingFace,

    /// <summary>
    /// A GGUF file on the host, passed as <c>model</c>.
    /// </summary>
    File,

    /// <summary>
    /// A URL to a GGUF file, passed as <c>model-url</c>.
    /// </summary>
    Url,
}
