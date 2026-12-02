namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// The GPU backend used by the llama.cpp server container.
/// </summary>
/// <remarks>
/// Each backend selects the matching <c>ghcr.io/ggml-org/llama.cpp:server-&lt;backend&gt;</c> image and passes the devices it needs to the container runtime.
/// </remarks>
public enum LlamaCppGpuBackend
{
    /// <summary>
    /// NVIDIA GPUs with CUDA 12 (<c>server-cuda</c>). Passes <c>--gpus all</c>, or <c>--device nvidia.com/gpu=all</c> with Podman.
    /// </summary>
    Cuda,

    /// <summary>
    /// NVIDIA GPUs with CUDA 13 (<c>server-cuda13</c>). Passes <c>--gpus all</c>, or <c>--device nvidia.com/gpu=all</c> with Podman.
    /// </summary>
    Cuda13,

    /// <summary>
    /// AMD GPUs with ROCm (<c>server-rocm</c>). Exposes <c>/dev/kfd</c> and <c>/dev/dri</c>.
    /// </summary>
    Rocm,

    /// <summary>
    /// Vulkan (<c>server-vulkan</c>). Exposes <c>/dev/dri</c>.
    /// </summary>
    Vulkan,

    /// <summary>
    /// Intel GPUs with SYCL (<c>server-intel</c>). Exposes <c>/dev/dri</c>.
    /// </summary>
    Intel,
}
