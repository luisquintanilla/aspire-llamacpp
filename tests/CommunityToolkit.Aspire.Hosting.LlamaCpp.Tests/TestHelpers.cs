using Aspire.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace CommunityToolkit.Aspire.Hosting.LlamaCpp.Tests;

internal static class TestHelpers
{
    public static async Task<IReadOnlyList<string>> GetArgumentsAsync(IResource resource, DistributedApplicationOperation operation = DistributedApplicationOperation.Run)
    {
        var result = await EvaluateAsync(resource, operation);
        return result.Arguments.Select(a => a.Value).ToList();
    }

    public static async Task<IReadOnlyDictionary<string, string>> GetEnvironmentAsync(IResource resource, DistributedApplicationOperation operation = DistributedApplicationOperation.Run)
    {
        var result = await EvaluateAsync(resource, operation);
        return result.EnvironmentVariables.ToDictionary(e => e.Key, e => e.Value);
    }

    public static async Task<IExecutionConfigurationResult> EvaluateAsync(IResource resource, DistributedApplicationOperation operation = DistributedApplicationOperation.Run)
    {
        var executionContext = new DistributedApplicationExecutionContext(new DistributedApplicationExecutionContextOptions(operation));
        var result = await ExecutionConfigurationBuilder.Create(resource)
            .WithArgumentsConfig()
            .WithEnvironmentVariablesConfig()
            .BuildAsync(executionContext, NullLogger.Instance, TestContext.Current.CancellationToken);

        if (result.Exception is not null)
        {
            throw result.Exception;
        }

        return result;
    }

    public static async Task<IReadOnlyList<string>> GetContainerRuntimeArgsAsync(IResource resource)
    {
        var args = new List<object>();
        var context = new ContainerRuntimeArgsCallbackContext(args, CancellationToken.None);
        foreach (var annotation in resource.Annotations.OfType<ContainerRuntimeArgsCallbackAnnotation>())
        {
            await annotation.Callback(context);
        }

        return args.Select(a => a.ToString()!).ToList();
    }

    public static IResourceBuilder<T> WithTestEndpoint<T>(this IResourceBuilder<T> builder, int port = 27000)
        where T : IResourceWithEndpoints =>
        builder.WithEndpoint("http", e =>
        {
            e.TargetPort ??= port;
            e.AllocatedEndpoint = new AllocatedEndpoint(e, "localhost", port);
        });
}
