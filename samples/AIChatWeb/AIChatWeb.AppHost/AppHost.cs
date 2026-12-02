var builder = DistributedApplication.CreateBuilder(args);

var llamacpp = builder.AddLlamaCpp("llamacpp")
    .WithDataVolume();
var chat = llamacpp.AddModel("chat", "bartowski/Llama-3.2-3B-Instruct-GGUF:Q4_K_M");
var embeddings = llamacpp.AddEmbeddingModel("embeddings", "second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0");

var markitdown = builder.AddContainer("markitdown", "mcp/markitdown")
    .WithArgs("--http", "--host", "0.0.0.0", "--port", "3001")
    .WithHttpEndpoint(targetPort: 3001, name: "http");

var webApp = builder.AddProject<Projects.AIChatWeb_Web>("aichatweb-app");
webApp
    .WithReference(chat)
    .WithReference(embeddings)
    .WaitFor(chat)
    .WaitFor(embeddings);
webApp
    .WithEnvironment("MARKITDOWN_MCP_URL", markitdown.GetEndpoint("http"));

builder.Build().Run();
