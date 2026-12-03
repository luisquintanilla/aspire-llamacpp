using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Utils;
using CommunityToolkit.Aspire.Hosting.LlamaCpp;

namespace Aspire.Hosting;

/// <summary>
/// Provides extension methods for adding llama.cpp resources to the application model.
/// </summary>
public static partial class LlamaCppResourceBuilderExtensions
{
    /// <summary>
    /// Adds a llama.cpp server container (<c>llama-server</c> in router mode) to the application model.
    /// </summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/>.</param>
    /// <param name="name">The name of the resource.</param>
    /// <param name="port">An optional fixed host port to bind to the llama.cpp container. This will be provided randomly by Aspire if not set.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// <para>
    /// The server runs in router mode: each model added with <c>AddModel</c> becomes a section in a generated
    /// <c>--models-preset</c> file and is loaded on startup. Reference the model resources from consuming projects.
    /// </para>
    /// <para>
    /// Downloaded models are cached in <c>/models</c> (<c>LLAMA_CACHE</c>) inside the container; use
    /// <see cref="WithDataVolume"/> to persist them. The image is pinned to an immutable llama.cpp build.
    /// </para>
    /// <para>
    /// The router exposes model management endpoints (<c>/models/load</c>, <c>/models/unload</c>, <c>POST /models</c>).
    /// Don't expose the server to untrusted networks; use <see cref="WithApiKey{T}"/> to require a key for the API.
    /// </para>
    /// </remarks>
    [AspireExport]
    public static IResourceBuilder<LlamaCppResource> AddLlamaCpp(this IDistributedApplicationBuilder builder, [ResourceName] string name, int? port = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        var resource = new LlamaCppResource(name);
        var state = resource.State;

        return builder.AddResource(resource)
            .WithAnnotation(new ContainerImageAnnotation { Image = LlamaCppContainerImageTags.Image, Tag = LlamaCppContainerImageTags.Tag, Registry = LlamaCppContainerImageTags.Registry })
            .WithIconName("BrainCircuit")
            .WithHttpEndpoint(port: port, targetPort: LlamaCppResource.DefaultContainerPort, name: LlamaCppResource.PrimaryEndpointName)
            .WithUrlForEndpoint(LlamaCppResource.PrimaryEndpointName, url => url.DisplayText = "Chat UI")
            .WithEnvironment(context =>
            {
                context.EnvironmentVariables["LLAMA_ARG_HOST"] = "0.0.0.0";
                context.EnvironmentVariables["LLAMA_ARG_PORT"] = LlamaCppResource.DefaultContainerPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.EnvironmentVariables["LLAMA_CACHE"] = LlamaCppResource.CacheDirectory;
                AddRouterEnvironment(context, state);
            })
            .WithContainerFiles(LlamaCppResource.PresetDirectory, (_, _) =>
                Task.FromResult<IEnumerable<ContainerFileSystemItem>>(
                [
                    new ContainerFile { Name = LlamaCppPresetWriter.FileName, Contents = LlamaCppPresetWriter.Write(resource, state) },
                ]))
            .WithArgs(context =>
            {
                if (state.Models.Count == 0)
                {
                    // Fail with a clear message before the container starts an empty router.
                    LlamaCppPresetWriter.Write(resource, state);
                }

                context.Args.Add("--models-preset");
                context.Args.Add($"{LlamaCppResource.PresetDirectory}/{LlamaCppPresetWriter.FileName}");
                AddRouterArgs(context, state);
            })
            .WithContainerRuntimeArgs(context => AddGpuRuntimeArgs(builder, context, state))
            .WithHttpHealthCheck("/health");
    }

    /// <summary>
    /// Adds a locally installed llama.cpp server (<c>llama-server</c> in router mode) to the application model.
    /// </summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/>.</param>
    /// <param name="name">The name of the resource.</param>
    /// <param name="port">An optional fixed port for the server. This will be provided randomly by Aspire if not set.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// <para>
    /// The server is <c>llama-server</c> from <c>PATH</c> (for example installed with <c>brew install llama.cpp</c> or
    /// <c>winget install llama.cpp</c>). If it isn't found, the <c>llama</c> CLI from <c>PATH</c> is used as <c>llama serve</c>
    /// (installed by <a href="https://llama.app">llama.app</a>). Use <see cref="WithExecutablePath"/> to choose a specific binary.
    /// The native build selects its own GPU backend (Metal, CUDA, Vulkan, ...), so there is no GPU configuration method.
    /// </para>
    /// <para>
    /// Models downloaded from Hugging Face use llama.cpp's default cache: <c>LLAMA_CACHE</c>, otherwise the standard Hugging Face
    /// hub cache (<c>HF_HUB_CACHE</c>, <c>HF_HOME/hub</c>, or <c>~/.cache/huggingface/hub</c>). They're shared with llama.app,
    /// other llama.cpp tools and <c>huggingface_hub</c> on the machine. The resource is excluded from the deployment manifest.
    /// </para>
    /// </remarks>
    [AspireExport]
    public static IResourceBuilder<LlamaCppExecutableResource> AddLlamaCppLocal(this IDistributedApplicationBuilder builder, [ResourceName] string name, int? port = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(name);

        var resource = new LlamaCppExecutableResource(name);
        var state = resource.State;
        string? presetPath = null;

        var resourceBuilder = builder.AddResource(resource);
        builder.Eventing.Subscribe<BeforeStartEvent>((_, _) =>
        {
            ResolveExecutable(resourceBuilder, LlamaCppExecutableResolver.FindOnPath);
            return Task.CompletedTask;
        });

        return resourceBuilder
            .WithIconName("BrainCircuit")
            .ExcludeFromManifest()
            .WithHttpEndpoint(port: port, name: LlamaCppExecutableResource.PrimaryEndpointName)
            .WithUrlForEndpoint(LlamaCppExecutableResource.PrimaryEndpointName, url => url.DisplayText = "Chat UI")
            .WithEnvironment(context => AddRouterEnvironment(context, state))
            .WithArgs(context =>
            {
                var preset = LlamaCppPresetWriter.Write(resource, state);
                presetPath ??= Path.Combine(Path.GetTempPath(), "aspire-llamacpp", $"{resource.Name}-{Guid.NewGuid():N}", LlamaCppPresetWriter.FileName);
                Directory.CreateDirectory(Path.GetDirectoryName(presetPath)!);
                File.WriteAllText(presetPath, preset);

                if (resource.UseServeSubcommand)
                {
                    context.Args.Add(LlamaCppExecutableResolver.ServeSubcommand);
                }

                var endpoint = resource.PrimaryEndpoint;
                context.Args.Add("--host");
                context.Args.Add(endpoint.EndpointAnnotation.TargetHost);
                context.Args.Add("--port");
                context.Args.Add(endpoint.Property(EndpointProperty.TargetPort));
                context.Args.Add("--models-preset");
                context.Args.Add(presetPath);
                AddRouterArgs(context, state);
            })
            .WithHttpHealthCheck("/health");
    }

    /// <summary>
    /// Sets the path of the llama.cpp server executable instead of resolving it from <c>PATH</c>.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="path">The path to <c>llama-server</c>, or to the <c>llama</c> CLI (run as <c>llama serve</c>). Relative paths are resolved from the AppHost directory.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    [AspireExport("withLlamaCppExecutablePath", MethodName = "withExecutablePath")]
    public static IResourceBuilder<LlamaCppExecutableResource> WithExecutablePath(this IResourceBuilder<LlamaCppExecutableResource> builder, string path)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var command = path.Contains('/') || path.Contains('\\')
            ? Path.GetFullPath(path, builder.ApplicationBuilder.AppHostDirectory)
            : path;
        builder.Resource.ExplicitCommand = command;
        builder.Resource.UseServeSubcommand = LlamaCppExecutableResolver.IsLlamaCli(command);
        return builder.WithCommand(command);
    }

    internal static void ResolveExecutable(IResourceBuilder<LlamaCppExecutableResource> builder, Func<string, string?> findOnPath)
    {
        var (command, useServe) = LlamaCppExecutableResolver.Resolve(builder.Resource.ExplicitCommand, findOnPath);
        builder.Resource.UseServeSubcommand = useServe;
        builder.WithCommand(command);
    }

    /// <summary>
    /// Configures the host port that the llama.cpp container is exposed on instead of a randomly assigned port.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="port">The port to bind on the host. If <see langword="null"/>, a random port is assigned.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    [AspireExport("withLlamaCppHostPort", MethodName = "withHostPort")]
    public static IResourceBuilder<LlamaCppResource> WithHostPort(this IResourceBuilder<LlamaCppResource> builder, int? port)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithEndpoint(LlamaCppResource.PrimaryEndpointName, endpoint => endpoint.Port = port);
    }

    /// <summary>
    /// Configures the port that the local llama.cpp server listens on instead of a randomly assigned port.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="port">The port to bind on the host. If <see langword="null"/>, a random port is assigned.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    [AspireExport("withLlamaCppLocalHostPort", MethodName = "withHostPort")]
    public static IResourceBuilder<LlamaCppExecutableResource> WithHostPort(this IResourceBuilder<LlamaCppExecutableResource> builder, int? port)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithEndpoint(LlamaCppExecutableResource.PrimaryEndpointName, endpoint => endpoint.Port = port);
    }

    /// <summary>
    /// Adds a data volume for the llama.cpp model cache (<c>LLAMA_CACHE</c>) so downloaded models persist across container restarts.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="name">The name of the volume. Defaults to an auto-generated name based on the application and resource names.</param>
    /// <param name="isReadOnly">A flag that indicates if this is a read-only volume.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// Pass the same volume name to several servers to share one cache between them.
    /// </remarks>
    [AspireExport("withLlamaCppDataVolume", MethodName = "withDataVolume")]
    public static IResourceBuilder<LlamaCppResource> WithDataVolume(this IResourceBuilder<LlamaCppResource> builder, string? name = null, bool isReadOnly = false)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithVolume(name ?? VolumeNameGenerator.Generate(builder, "models"), LlamaCppResource.CacheDirectory, isReadOnly);
    }

    /// <summary>
    /// Adds GPU support to the llama.cpp container.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="backend">The GPU backend, defaults to <see cref="LlamaCppGpuBackend.Cuda"/>.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// <para>
    /// Switches to the matching <c>server-&lt;backend&gt;</c> image (unless the image tag was changed with <c>WithImageTag</c>)
    /// and passes the devices the backend needs to the container runtime:
    /// <c>--gpus all</c> (or <c>--device nvidia.com/gpu=all</c> with Podman) for CUDA,
    /// <c>/dev/kfd</c> and <c>/dev/dri</c> for ROCm, and <c>/dev/dri</c> for Vulkan and Intel.
    /// Calling this method again replaces the backend.
    /// </para>
    /// <para>
    /// Runtime arguments only apply when running locally. When publishing, configure GPUs on the target platform.
    /// </para>
    /// </remarks>
    [AspireExport("withLlamaCppGPUSupport", MethodName = "withGPUSupport")]
    public static IResourceBuilder<LlamaCppResource> WithGPUSupport(this IResourceBuilder<LlamaCppResource> builder, LlamaCppGpuBackend backend = LlamaCppGpuBackend.Cuda)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var tag = backend switch
        {
            LlamaCppGpuBackend.Cuda => LlamaCppContainerImageTags.CudaTag,
            LlamaCppGpuBackend.Cuda13 => LlamaCppContainerImageTags.Cuda13Tag,
            LlamaCppGpuBackend.Rocm => LlamaCppContainerImageTags.RocmTag,
            LlamaCppGpuBackend.Vulkan => LlamaCppContainerImageTags.VulkanTag,
            LlamaCppGpuBackend.Intel => LlamaCppContainerImageTags.IntelTag,
            _ => throw new ArgumentException("Invalid GPU backend", nameof(backend)),
        };

        builder.Resource.State.GpuBackend = backend;
        if (builder.Resource.TryGetLastAnnotation<ContainerImageAnnotation>(out var image)
            && image.Registry == LlamaCppContainerImageTags.Registry
            && image.Image == LlamaCppContainerImageTags.Image
            && LlamaCppContainerImageTags.AllTags.Contains(image.Tag))
        {
            image.Tag = tag;
        }

        return builder;
    }

    /// <summary>
    /// Sets the <c>HF_TOKEN</c> environment variable so llama.cpp can download gated Hugging Face models.
    /// </summary>
    /// <typeparam name="T">The llama.cpp resource type.</typeparam>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="token">A parameter resource that contains the Hugging Face token.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>Calling this method again replaces the token.</remarks>
    [AspireExport("withLlamaCppHuggingFaceToken", MethodName = "withHuggingFaceToken")]
    public static IResourceBuilder<T> WithHuggingFaceToken<T>(this IResourceBuilder<T> builder, IResourceBuilder<ParameterResource> token)
        where T : ILlamaCppResource
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(token);

        LlamaCppResourceExtensions.GetState(builder.Resource).HuggingFaceToken = token.Resource;
        return builder;
    }

    /// <summary>
    /// Requires an API key for the llama.cpp API (<c>LLAMA_API_KEY</c>) and adds it to the connection string as <c>Key</c>.
    /// </summary>
    /// <typeparam name="T">The llama.cpp resource type.</typeparam>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="apiKey">A parameter resource that contains the API key.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// <c>/health</c> and <c>/models</c> stay public; the OpenAI-compatible API and model management routes require the key.
    /// Calling this method again replaces the key.
    /// </remarks>
    [AspireExport("withLlamaCppApiKey", MethodName = "withApiKey")]
    public static IResourceBuilder<T> WithApiKey<T>(this IResourceBuilder<T> builder, IResourceBuilder<ParameterResource> apiKey)
        where T : ILlamaCppResource
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(apiKey);

        LlamaCppResourceExtensions.GetState(builder.Resource).ApiKey = apiKey.Resource;
        return builder;
    }

    /// <summary>
    /// Enables or disables llama.cpp's built-in web chat UI. It's enabled by default.
    /// </summary>
    /// <typeparam name="T">The llama.cpp resource type.</typeparam>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="enabled"><see langword="true"/> to serve the web UI at <c>/</c>; <see langword="false"/> to pass <c>--no-ui</c>.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    [AspireExport("withLlamaCppWebUI", MethodName = "withWebUI")]
    public static IResourceBuilder<T> WithWebUI<T>(this IResourceBuilder<T> builder, bool enabled = true)
        where T : ILlamaCppResource
    {
        ArgumentNullException.ThrowIfNull(builder);

        LlamaCppResourceExtensions.GetState(builder.Resource).WebUIEnabled = enabled;
        return builder;
    }

    /// <summary>
    /// Sets a server-wide default option for every model (the <c>[*]</c> section of the models preset).
    /// </summary>
    /// <typeparam name="T">The llama.cpp resource type.</typeparam>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/>.</param>
    /// <param name="key">A <c>llama-server</c> argument name without leading dashes (for example <c>n-gpu-layers</c>), a short form (<c>ngl</c>), or an <c>LLAMA_ARG_*</c> name.</param>
    /// <param name="value">The value. Booleans are written as <c>true</c>/<c>false</c>.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>Model options override server options. Calling this method again with the same key replaces the value.</remarks>
    [AspireExport("withLlamaCppServerOption", MethodName = "withServerOption")]
    public static IResourceBuilder<T> WithServerOption<T>(this IResourceBuilder<T> builder, string key, object value)
        where T : ILlamaCppResource
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        LlamaCppResourceExtensions.GetState(builder.Resource).GlobalOptions[key] = LlamaCppPresetWriter.FormatValue(value);
        return builder;
    }

    private static void AddRouterEnvironment(EnvironmentCallbackContext context, LlamaCppServerState state)
    {
        // Allow every model to stay loaded; the router refuses to start if more models load on startup than this.
        context.EnvironmentVariables["LLAMA_ARG_MODELS_MAX"] = Math.Max(state.Models.Count, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (state.ApiKey is not null)
        {
            context.EnvironmentVariables["LLAMA_API_KEY"] = state.ApiKey;
        }

        if (state.HuggingFaceToken is not null)
        {
            context.EnvironmentVariables["HF_TOKEN"] = state.HuggingFaceToken;
        }
    }

    private static void AddRouterArgs(CommandLineArgsCallbackContext context, LlamaCppServerState state)
    {
        if (!state.WebUIEnabled)
        {
            context.Args.Add("--no-ui");
        }
    }

    private static void AddGpuRuntimeArgs(IDistributedApplicationBuilder builder, ContainerRuntimeArgsCallbackContext context, LlamaCppServerState state)
    {
        switch (state.GpuBackend)
        {
            case LlamaCppGpuBackend.Cuda or LlamaCppGpuBackend.Cuda13:
                if (builder.GetContainerRuntime() == "podman")
                {
                    context.Args.Add("--device");
                    context.Args.Add("nvidia.com/gpu=all");
                }
                else
                {
                    context.Args.Add("--gpus");
                    context.Args.Add("all");
                }
                break;
            case LlamaCppGpuBackend.Rocm:
                context.Args.Add("--device");
                context.Args.Add("/dev/kfd");
                context.Args.Add("--device");
                context.Args.Add("/dev/dri");
                break;
            case LlamaCppGpuBackend.Vulkan or LlamaCppGpuBackend.Intel:
                context.Args.Add("--device");
                context.Args.Add("/dev/dri");
                break;
        }
    }

    private static string? GetContainerRuntime(this IDistributedApplicationBuilder builder)
        // For config names, see https://github.com/dotnet/aspire/blob/91481d9b5a5602d3d641fa8ade554c95bcac22b5/src/Shared/KnownConfigNames.cs
        => (builder.Configuration["ASPIRE_CONTAINER_RUNTIME"]
        ?? builder.Configuration["DOTNET_ASPIRE_CONTAINER_RUNTIME"])?.ToLowerInvariant();
}
