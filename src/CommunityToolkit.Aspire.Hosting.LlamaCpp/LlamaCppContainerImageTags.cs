namespace CommunityToolkit.Aspire.Hosting.LlamaCpp;

/// <summary>
/// Container image tags for the llama.cpp server (<c>ghcr.io/ggml-org/llama.cpp</c>).
/// </summary>
/// <remarks>
/// Tags are pinned to an immutable llama.cpp build (<c>b&lt;N&gt;</c>) so the router-mode behavior the integration
/// depends on doesn't change underneath an app. The floating <c>server</c> tags move several times a day.
/// </remarks>
internal static class LlamaCppContainerImageTags
{
    /// <summary>ghcr.io</summary>
    public const string Registry = "ghcr.io";

    /// <summary>ggml-org/llama.cpp</summary>
    public const string Image = "ggml-org/llama.cpp";

    /// <summary>The pinned llama.cpp build.</summary>
    public const string Build = "b12921";

    /// <summary>server-b12921 (CPU; linux/amd64, linux/arm64)</summary>
    public const string Tag = $"server-{Build}";

    /// <summary>server-cuda-b12921</summary>
    public const string CudaTag = $"server-cuda-{Build}";

    /// <summary>server-cuda13-b12921</summary>
    public const string Cuda13Tag = $"server-cuda13-{Build}";

    /// <summary>server-rocm-b12921</summary>
    public const string RocmTag = $"server-rocm-{Build}";

    /// <summary>server-vulkan-b12921</summary>
    public const string VulkanTag = $"server-vulkan-{Build}";

    /// <summary>server-intel-b12921</summary>
    public const string IntelTag = $"server-intel-{Build}";

    internal static readonly string[] AllTags = [Tag, CudaTag, Cuda13Tag, RocmTag, VulkanTag, IntelTag];
}
