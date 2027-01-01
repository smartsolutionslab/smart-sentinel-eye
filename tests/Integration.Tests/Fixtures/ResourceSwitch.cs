namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>Stops and starts resources of the shared stack, and waits until each has happened.</summary>
internal sealed class ResourceSwitch(AspireFixture aspire, ITestOutputHelper output)
{
    // "Terminated" has no KnownResourceStates constant.
    private static readonly string[] StoppedStates =
    [
        KnownResourceStates.Finished,
        KnownResourceStates.Exited,
        "Terminated",
    ];

    public async Task StopAsync(string resource)
    {
        await CommandAsync(resource, KnownResourceCommands.StopCommand);
        await aspire.App.ResourceNotifications
            .WaitForResourceAsync(
                resource,
                found => found.Snapshot.State?.Text is { } state
                    && StoppedStates.Contains(state, StringComparer.OrdinalIgnoreCase),
                CancellationToken.None)
            .WaitAsync(TimeSpan.FromMinutes(1));
    }

    public async Task StartAsync(string resource)
    {
        await CommandAsync(resource, KnownResourceCommands.StartCommand);

        // On its way up a resource passes through an unavailable state, at which the default gives up.
        await aspire.App.ResourceNotifications
            .WaitForResourceHealthyAsync(resource, WaitBehavior.WaitOnResourceUnavailable, CancellationToken.None)
            .WaitAsync(TimeSpan.FromMinutes(2));
    }

    private async Task CommandAsync(string resource, string command)
    {
        var commands = aspire.App.Services.GetRequiredService<ResourceCommandService>();
        var result = await commands.ExecuteCommandAsync(resource, command, CancellationToken.None);
        output.WriteLine($"{DateTimeOffset.UtcNow:O} {command} {resource}: success={result.Success} {result.Message}");
    }
}
