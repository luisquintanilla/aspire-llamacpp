using Aspire.Hosting;
using Aspire.Hosting.Utils;
using System.Data.Common;

namespace CommunityToolkit.Aspire.Hosting.LlamaCpp.Tests;

public class AddLlamaCppTests
{
    private const string ChatRepo = "bartowski/SmolLM2-135M-Instruct-GGUF:Q4_K_M";
    private const string EmbedRepo = "second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0";

    [Fact]
    public void AddLlamaCppRegistersContainerWithPinnedImageEndpointAndHealthCheck()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");

        Assert.True(llama.Resource.TryGetLastAnnotation<ContainerImageAnnotation>(out var image));
        Assert.Equal("ghcr.io", image.Registry);
        Assert.Equal("ggml-org/llama.cpp", image.Image);
        Assert.Equal(LlamaCppContainerImageTags.Tag, image.Tag);
        Assert.StartsWith("server-b", image.Tag);

        var endpoint = Assert.Single(llama.Resource.Annotations.OfType<EndpointAnnotation>());
        Assert.Equal("http", endpoint.Name);
        Assert.Equal(8080, endpoint.TargetPort);
        Assert.Null(endpoint.Port);

        Assert.Single(llama.Resource.Annotations.OfType<HealthCheckAnnotation>());
        var files = Assert.Single(llama.Resource.Annotations.OfType<ContainerFileSystemCallbackAnnotation>());
        Assert.Equal("/presets", files.DestinationPath);
    }

    [Fact]
    public void AddLlamaCppWithPortSetsHostPort()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp", port: 9000);

        var endpoint = Assert.Single(llama.Resource.Annotations.OfType<EndpointAnnotation>());
        Assert.Equal(9000, endpoint.Port);

        llama.WithHostPort(9100);
        Assert.Equal(9100, endpoint.Port);
    }

    [Fact]
    public async Task ContainerEnvironmentConfiguresRouterWithoutSecretsByDefault()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");
        llama.AddModel("chat", ChatRepo);
        llama.AddEmbeddingModel("embed", EmbedRepo);

        var env = await TestHelpers.GetEnvironmentAsync(llama.Resource);

        Assert.Equal("0.0.0.0", env["LLAMA_ARG_HOST"]);
        Assert.Equal("8080", env["LLAMA_ARG_PORT"]);
        Assert.Equal("/models", env["LLAMA_CACHE"]);
        Assert.Equal("2", env["LLAMA_ARG_MODELS_MAX"]);
        Assert.False(env.ContainsKey("LLAMA_API_KEY"));
        Assert.False(env.ContainsKey("HF_TOKEN"));
    }

    [Fact]
    public async Task ContainerArgumentsPointAtGeneratedPreset()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");
        llama.AddModel("chat", ChatRepo);

        Assert.Equal(["--models-preset", "/presets/models.ini"], await TestHelpers.GetArgumentsAsync(llama.Resource));
    }

    [Fact]
    public async Task WithWebUIIsIdempotentAndReversible()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp").WithWebUI(false).WithWebUI(false);
        llama.AddModel("chat", ChatRepo);

        Assert.Equal(["--models-preset", "/presets/models.ini", "--no-ui"], await TestHelpers.GetArgumentsAsync(llama.Resource));

        var reenabled = DistributedApplication.CreateBuilder().AddLlamaCpp("llamacpp").WithWebUI(false).WithWebUI();
        reenabled.AddModel("chat", ChatRepo);
        Assert.Equal(["--models-preset", "/presets/models.ini"], await TestHelpers.GetArgumentsAsync(reenabled.Resource));
    }

    [Theory]
    [InlineData(DistributedApplicationOperation.Run)]
    [InlineData(DistributedApplicationOperation.Publish)]
    public async Task ServerWithoutModelsFailsWhenArgumentsAreEvaluated(DistributedApplicationOperation operation)
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");

        var exception = await Assert.ThrowsAsync<DistributedApplicationException>(() => TestHelpers.GetArgumentsAsync(llama.Resource, operation));

        Assert.Contains("'llamacpp' has no models", exception.Message);
        Assert.Contains("AddModel", exception.Message);
    }

    [Fact]
    public void PresetContainsModelsInOrderWithOptions()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp")
            .WithServerOption("n-gpu-layers", 99)
            .WithServerOption("jinja", true);
        llama.AddModel("chat", ChatRepo).WithContextSize(4096).WithModelOption("temp", 0.5);
        llama.AddEmbeddingModel("embed", EmbedRepo).WithModelOption("pooling", "mean");
        llama.AddModelFromUrl("url-model", "https://example.com/model.gguf").AsEmbeddingModel();

        var preset = LlamaCppPresetWriter.Write(llama.Resource, llama.Resource.State);

        Assert.Equal(
            """
            version = 1

            [*]
            jinja = true
            n-gpu-layers = 99

            [chat]
            hf-repo = bartowski/SmolLM2-135M-Instruct-GGUF:Q4_K_M
            load-on-startup = true
            ctx-size = 4096
            temp = 0.5

            [embed]
            hf-repo = second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0
            load-on-startup = true
            embeddings = true
            pooling = mean

            [url-model]
            model-url = https://example.com/model.gguf
            load-on-startup = true
            embeddings = true

            """.ReplaceLineEndings("\n"),
            preset);
    }

    [Fact]
    public void OptionSettersReplaceValues()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp").WithServerOption("ngl", 1).WithServerOption("ngl", 2);
        llama.AddModel("chat", ChatRepo).WithContextSize(1024).WithContextSize(2048);

        var preset = LlamaCppPresetWriter.Write(llama.Resource, llama.Resource.State);

        Assert.Single(preset.Split('\n'), l => l.StartsWith("ngl"));
        Assert.Contains("ngl = 2\n", preset);
        Assert.Single(preset.Split('\n'), l => l.StartsWith("ctx-size"));
        Assert.Contains("ctx-size = 2048\n", preset);
    }

    [Theory]
    [InlineData("bad\nkey", "value")]
    [InlineData("key", "bad\nvalue")]
    [InlineData("bad=key", "value")]
    [InlineData("[section]", "value")]
    public void PresetRejectsInjection(string key, string value)
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");
        llama.AddModel("chat", ChatRepo).WithModelOption(key, value);

        Assert.Throws<DistributedApplicationException>(() => LlamaCppPresetWriter.Write(llama.Resource, llama.Resource.State));
    }

    [Theory]
    [InlineData("bartowski/SmolLM2-135M-Instruct-GGUF:Q4_K_M", "llamacpp-SmolLM2-135M-Instruct-GGUF")]
    [InlineData("ggml-org/gemma-3-1b-it-GGUF", "llamacpp-gemma-3-1b-it-GGUF")]
    [InlineData("unsloth/Qwen3-0.6B-GGUF:q4_k_m", "llamacpp-Qwen3-0-6B-GGUF")]
    public void AddModelGeneratesResourceName(string repo, string expectedName)
    {
        var builder = DistributedApplication.CreateBuilder();
        var model = builder.AddLlamaCpp("llamacpp").AddModel(repo);

        Assert.Equal(expectedName, model.Resource.Name);
        Assert.Equal(expectedName, model.Resource.ServedModelName);
        Assert.Equal(repo, model.Resource.Model);
        Assert.Equal(LlamaCppModelSource.HuggingFace, model.Resource.Source);
    }

    [Fact]
    public void DuplicateServedModelNamesAreRejected()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");
        llama.AddModel("chat", ChatRepo);
        var embed = llama.AddEmbeddingModel("embed", EmbedRepo);

        Assert.Throws<DistributedApplicationException>(() => embed.WithServedModelName("chat"));
        Assert.Equal("embed", embed.Resource.ServedModelName);

        embed.WithServedModelName("embedder").WithServedModelName("embedder");
        Assert.Throws<DistributedApplicationException>(() => llama.AddModelFromUrl("embedder", "https://example.com/m.gguf"));
        Assert.Equal(2, llama.Resource.Models.Count);
    }

    [Fact]
    public void AddModelFromFileMountsDirectoryReadOnly()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");
        var path = Path.Combine(Path.GetTempPath(), "models", "tiny.gguf");
        var model = llama.AddModelFromFile("tiny", path);

        var mount = Assert.Single(llama.Resource.Annotations.OfType<ContainerMountAnnotation>());
        Assert.Equal(Path.GetDirectoryName(path), mount.Source);
        Assert.Equal("/mnt/models/tiny", mount.Target);
        Assert.Equal(ContainerMountType.BindMount, mount.Type);
        Assert.True(mount.IsReadOnly);
        Assert.Equal(LlamaCppModelSource.File, model.Resource.Source);
        Assert.Contains("model = /mnt/models/tiny/tiny.gguf\n", LlamaCppPresetWriter.Write(llama.Resource, llama.Resource.State));
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("ftp://example.com/model.gguf")]
    public void AddModelFromUrlRequiresHttpUrl(string url)
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");

        Assert.Throws<ArgumentException>(() => llama.AddModelFromUrl("m", url));
        Assert.Empty(llama.Resource.Models);
    }

    [Fact]
    public async Task ConnectionStringsUseEndpointFormat()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp").WithTestEndpoint();
        var model = llama.AddModel("chat", ChatRepo);

        Assert.Equal("Endpoint=http://localhost:27000", await llama.Resource.ConnectionStringExpression.GetValueAsync(default));
        Assert.Equal("Endpoint={llamacpp.bindings.http.scheme}://{llamacpp.bindings.http.host}:{llamacpp.bindings.http.port}", llama.Resource.ConnectionStringExpression.ValueExpression);
        Assert.Equal("Endpoint=http://localhost:27000;Model=chat", await model.Resource.ConnectionStringExpression.GetValueAsync(default));

        var serverProperties = ((IResourceWithConnectionString)llama.Resource).GetConnectionProperties().ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal(["Host", "Port", "Uri"], serverProperties.Keys);
        var modelProperties = ((IResourceWithConnectionString)model.Resource).GetConnectionProperties().ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal(["Host", "Port", "Uri", "Model"], modelProperties.Keys);
        Assert.Equal("chat", await modelProperties["Model"].GetValueAsync(default));
    }

    [Fact]
    public async Task ApiKeyFlowsToEnvironmentAndConnectionStringAndIsReplaced()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.Configuration["Parameters:old-key"] = "old";
        builder.Configuration["Parameters:api-key"] = "s3cret";
        var llama = builder.AddLlamaCpp("llamacpp").WithTestEndpoint()
            .WithApiKey(builder.AddParameter("old-key", secret: true))
            .WithApiKey(builder.AddParameter("api-key", secret: true));
        var model = llama.AddModel("chat", ChatRepo);

        var env = await TestHelpers.GetEnvironmentAsync(llama.Resource);
        Assert.Equal("s3cret", env["LLAMA_API_KEY"]);

        var connection = new DbConnectionStringBuilder { ConnectionString = await model.Resource.ConnectionStringExpression.GetValueAsync(default) };
        Assert.Equal("http://localhost:27000", connection["Endpoint"]);
        Assert.Equal("s3cret", connection["Key"]);
        Assert.Equal("chat", connection["Model"]);

        var properties = ((IResourceWithConnectionString)llama.Resource).GetConnectionProperties().Select(p => p.Key);
        Assert.Equal(["Host", "Port", "Uri", "Key"], properties);
    }

    [Fact]
    public async Task WithHuggingFaceTokenSetsEnvironmentVariable()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.Configuration["Parameters:hf-token"] = "hf_test";
        var llama = builder.AddLlamaCpp("llamacpp").WithHuggingFaceToken(builder.AddParameter("hf-token", secret: true));
        llama.AddModel("chat", ChatRepo);

        var env = await TestHelpers.GetEnvironmentAsync(llama.Resource);

        Assert.Equal("hf_test", env["HF_TOKEN"]);
    }

    [Fact]
    public async Task ConsumerReferencingModelGetsModelConnectionAndWaitsForModel()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp").WithTestEndpoint();
        var model = llama.AddModel("chat", ChatRepo);
        var consumer = builder.AddExecutable("consumer", "dotnet", ".").WithReference(model).WaitFor(model);

        var env = await TestHelpers.GetEnvironmentAsync(consumer.Resource);
        var connection = new DbConnectionStringBuilder { ConnectionString = env["ConnectionStrings__chat"] };

        Assert.Equal("http://localhost:27000", connection["Endpoint"]);
        Assert.Equal("chat", connection["Model"]);
        Assert.Same(llama.Resource, model.Resource.Parent);

        // Aspire skips IResourceWithoutLifetime resources in WaitFor, so the model must not implement it.
        Assert.False(model.Resource is IResourceWithoutLifetime);
        var waits = consumer.Resource.Annotations.OfType<WaitAnnotation>();
        Assert.Contains(waits, w => w.Resource == model.Resource && w.WaitType == WaitType.WaitUntilHealthy);
    }

    [Fact]
    public void EachModelHasItsOwnHealthCheckAndCommands()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");
        var chat = llama.AddModel("chat", ChatRepo);
        var embed = llama.AddEmbeddingModel("embed", EmbedRepo);

        var chatCheck = Assert.Single(chat.Resource.Annotations.OfType<HealthCheckAnnotation>());
        var embedCheck = Assert.Single(embed.Resource.Annotations.OfType<HealthCheckAnnotation>());
        Assert.NotEqual(chatCheck.Key, embedCheck.Key);

        Assert.Equal(["load-model", "unload-model"], chat.Resource.Annotations.OfType<ResourceCommandAnnotation>().Select(c => c.Name));
    }

    [Theory]
    [InlineData(LlamaCppGpuBackend.Cuda, "server-cuda-b", new[] { "--gpus", "all" })]
    [InlineData(LlamaCppGpuBackend.Cuda13, "server-cuda13-b", new[] { "--gpus", "all" })]
    [InlineData(LlamaCppGpuBackend.Rocm, "server-rocm-b", new[] { "--device", "/dev/kfd", "--device", "/dev/dri" })]
    [InlineData(LlamaCppGpuBackend.Vulkan, "server-vulkan-b", new[] { "--device", "/dev/dri" })]
    [InlineData(LlamaCppGpuBackend.Intel, "server-intel-b", new[] { "--device", "/dev/dri" })]
    public async Task WithGPUSupportSwitchesImageAndRuntimeArgs(LlamaCppGpuBackend backend, string tagPrefix, string[] expectedArgs)
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp").WithGPUSupport(LlamaCppGpuBackend.Vulkan).WithGPUSupport(backend);

        Assert.True(llama.Resource.TryGetLastAnnotation<ContainerImageAnnotation>(out var image));
        Assert.StartsWith(tagPrefix, image.Tag);
        Assert.EndsWith(LlamaCppContainerImageTags.Build, image.Tag);
        Assert.Equal(expectedArgs, await TestHelpers.GetContainerRuntimeArgsAsync(llama.Resource));
    }

    [Theory]
    [InlineData("ASPIRE_CONTAINER_RUNTIME")]
    [InlineData("DOTNET_ASPIRE_CONTAINER_RUNTIME")]
    public async Task WithCudaSupportOnPodmanUsesCdiDevice(string configKey)
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.Configuration[configKey] = "podman";
        var llama = builder.AddLlamaCpp("llamacpp").WithGPUSupport();

        Assert.Equal(["--device", "nvidia.com/gpu=all"], await TestHelpers.GetContainerRuntimeArgsAsync(llama.Resource));
    }

    [Fact]
    public void WithGPUSupportKeepsCustomImageTag()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp").WithImageTag("server-cuda-custom").WithGPUSupport();

        Assert.True(llama.Resource.TryGetLastAnnotation<ContainerImageAnnotation>(out var image));
        Assert.Equal("server-cuda-custom", image.Tag);
    }

    [Fact]
    public async Task NoGpuMeansNoRuntimeArgs()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp");

        Assert.Empty(await TestHelpers.GetContainerRuntimeArgsAsync(llama.Resource));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("shared-llama-cache")]
    public void WithDataVolumeMountsCache(string? volumeName)
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCpp("llamacpp").WithDataVolume(volumeName);

        var mount = Assert.Single(llama.Resource.Annotations.OfType<ContainerMountAnnotation>());
        Assert.Equal(volumeName ?? VolumeNameGenerator.Generate(llama, "models"), mount.Source);
        Assert.Equal("/models", mount.Target);
        Assert.Equal(ContainerMountType.Volume, mount.Type);
        Assert.False(mount.IsReadOnly);
    }

    [Fact]
    public async Task AddLlamaCppLocalWritesPresetAndPassesHostPort()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCppLocal("llamacpp").WithTestEndpoint(27010);
        llama.AddModel("chat", ChatRepo);
        var file = Path.Combine(Path.GetTempPath(), "models", "tiny.gguf");
        llama.AddModelFromFile("tiny", file);

        var args = await TestHelpers.GetArgumentsAsync(llama.Resource);
        var env = await TestHelpers.GetEnvironmentAsync(llama.Resource);

        Assert.Equal("llama-server", llama.Resource.Command);
        Assert.Equal(["--host", "localhost", "--port", "27010", "--models-preset"], args.Take(5));
        var preset = await File.ReadAllTextAsync(args[5], TestContext.Current.CancellationToken);
        Assert.Contains("[chat]\nhf-repo = " + ChatRepo, preset);
        Assert.Contains($"model = {file}\n", preset);
        Assert.Empty(llama.Resource.Annotations.OfType<ContainerMountAnnotation>());
        Assert.False(env.ContainsKey("LLAMA_CACHE"));
        Assert.Equal("2", env["LLAMA_ARG_MODELS_MAX"]);
        Assert.True(llama.Resource.TryGetLastAnnotation<ManifestPublishingCallbackAnnotation>(out _));
    }

    [Fact]
    public void WithExecutablePathResolvesRelativePaths()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCppLocal("llamacpp");

        llama.WithExecutablePath("llama-server-custom");
        Assert.Equal("llama-server-custom", llama.Resource.Command);

        llama.WithExecutablePath(Path.Combine("tools", "llama-server"));
        Assert.Equal(Path.GetFullPath(Path.Combine("tools", "llama-server"), builder.AppHostDirectory), llama.Resource.Command);
    }

    [Theory]
    [InlineData(null, new[] { "llama-server", "llama" }, "llama-server", false)]
    [InlineData(null, new[] { "llama" }, "llama", true)]
    [InlineData(null, new string[0], "llama-server", false)]
    [InlineData("custom-server", new[] { "llama-server", "llama" }, "custom-server", false)]
    [InlineData("tools/llama.exe", new[] { "llama-server" }, "tools/llama.exe", true)]
    public void ResolverPrefersExplicitThenLlamaServerThenLlamaCli(string? explicitCommand, string[] onPath, string expectedCommand, bool expectedServe)
    {
        var (command, useServe) = LlamaCppExecutableResolver.Resolve(explicitCommand, name => onPath.Contains(name) ? name : null);

        Assert.Equal(expectedCommand, command);
        Assert.Equal(expectedServe, useServe);
    }

    [Fact]
    public void FindOnPathHonorsPathOrderAndExtensions()
    {
        var root = Directory.CreateTempSubdirectory("llamacpp-path-").FullName;
        try
        {
            var first = Directory.CreateDirectory(Path.Combine(root, "a")).FullName;
            var second = Directory.CreateDirectory(Path.Combine(root, "b")).FullName;
            File.WriteAllText(Path.Combine(second, "llama.exe"), "");
            File.WriteAllText(Path.Combine(first, "llama"), "");
            var path = string.Join(Path.PathSeparator, Path.Combine(root, "missing"), first, second);

            Assert.Equal(Path.Combine(second, "llama.exe"), LlamaCppExecutableResolver.FindOnPath("llama", path, ".com;.exe"));
            Assert.Equal(Path.Combine(first, "llama"), LlamaCppExecutableResolver.FindOnPath("llama", path, null));
            Assert.Null(LlamaCppExecutableResolver.FindOnPath("llama-server", path, ".exe"));
            Assert.Null(LlamaCppExecutableResolver.FindOnPath("llama", null, null));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task LocalServerFallsBackToLlamaServeWhenOnlyLlamaCliIsOnPath()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCppLocal("llamacpp").WithTestEndpoint(27011);
        llama.AddModel("chat", ChatRepo);

        LlamaCppResourceBuilderExtensions.ResolveExecutable(llama, name => name == "llama" ? name : null);
        var args = await TestHelpers.GetArgumentsAsync(llama.Resource);

        Assert.Equal("llama", llama.Resource.Command);
        Assert.Equal(["serve", "--host", "localhost", "--port", "27011", "--models-preset"], args.Take(6));
    }

    [Fact]
    public async Task ExplicitExecutablePathSkipsLlamaCliFallback()
    {
        var builder = DistributedApplication.CreateBuilder();
        var llama = builder.AddLlamaCppLocal("llamacpp").WithTestEndpoint(27012).WithExecutablePath(Path.Combine("bin", "llama-server"));
        llama.AddModel("chat", ChatRepo);

        LlamaCppResourceBuilderExtensions.ResolveExecutable(llama, name => name == "llama" ? name : null);
        var args = await TestHelpers.GetArgumentsAsync(llama.Resource);

        Assert.Equal(Path.GetFullPath(Path.Combine("bin", "llama-server"), builder.AppHostDirectory), llama.Resource.Command);
        Assert.Equal("--host", args[0]);
    }

    [Fact]
    public void GenericSettersWorkOnLocalResource()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.Configuration["Parameters:key"] = "k";
        var llama = builder.AddLlamaCppLocal("llamacpp")
            .WithApiKey(builder.AddParameter("key", secret: true))
            .WithWebUI(false)
            .WithServerOption("ngl", 99);

        Assert.NotNull(llama.Resource.State.ApiKey);
        Assert.False(llama.Resource.State.WebUIEnabled);
        Assert.Equal("99", llama.Resource.State.GlobalOptions["ngl"]);
    }
}
