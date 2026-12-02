using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);

builder.AddLlamaCppClient("chat").AddChatClient();
builder.AddLlamaCppClient("embed").AddEmbeddingGenerator();

using var host = builder.Build();

var chatClient = host.Services.GetRequiredService<IChatClient>();
var response = await chatClient.GetResponseAsync("In one short sentence, what is llama.cpp?", new ChatOptions { MaxOutputTokens = 32 });
Console.WriteLine($"chat: {response.Text}");

var generator = host.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
var embedding = await generator.GenerateVectorAsync("Aspire orchestrates llama.cpp");
Console.WriteLine($"embed: {embedding.Length} dimensions");

if (string.IsNullOrWhiteSpace(response.Text) || embedding.Length == 0)
{
    return 1;
}

return 0;
