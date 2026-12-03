var builder = DistributedApplication.CreateBuilder(args);

// One llama.cpp router server hosting a chat model and an embedding model (CPU, tiny GGUFs).
// Pass --LlamaCpp:Local=true to run the native server instead of the container
// (llama-server from PATH, or `llama serve` from llama.app).
IResourceBuilder<ILlamaCppResource> llamacpp = bool.TryParse(builder.Configuration["LlamaCpp:Local"], out var local) && local
    ? builder.AddLlamaCppLocal("llamacpp")
    : builder.AddLlamaCpp("llamacpp").WithDataVolume();

var chat = llamacpp.AddModel("chat", "bartowski/SmolLM2-135M-Instruct-GGUF:Q4_K_M");
var embed = llamacpp.AddEmbeddingModel("embed", "second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0");

// Consumers reference the model, not the server: the connection string carries Endpoint + Model.
builder.AddDotnetProject("client", "../Minimal.Client/Minimal.Client.csproj")
    .WithReference(chat)
    .WithReference(embed)
    .WaitFor(chat)
    .WaitFor(embed);

builder.Build().Run();
