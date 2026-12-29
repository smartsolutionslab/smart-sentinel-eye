using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using Aspire.Hosting.ApplicationModel;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>
/// A second process of a service the stack already runs, started the way Aspire started the first one: same command,
/// same environment, a port of its own. The stack stays at one instance of everything (ADR-0153); only the test that
/// holds this object sees two.
/// </summary>
public sealed class SecondInstance : IAsyncDisposable
{
    private static readonly TimeSpan StartDeadline = TimeSpan.FromSeconds(90);
    private const int KeptLines = 60;

    private readonly Process process;
    private readonly ConcurrentQueue<string> log = new();

    private SecondInstance(Process process, Uri address)
    {
        this.process = process;
        Address = address;
    }

    public Uri Address { get; }

    public static async Task<SecondInstance> StartAsync(AspireFixture aspire, string resourceName)
    {
        var first = await aspire.App.ResourceNotifications.WaitForResourceAsync(
            resourceName, resource => resource.Snapshot.State?.Text == KnownResourceStates.Running);
        Uri address = new($"http://localhost:{FreePort()}");

        SecondInstance second = new(new Process { StartInfo = CommandOf(first.Snapshot, address) }, address);
        second.process.OutputDataReceived += second.Keep;
        second.process.ErrorDataReceived += second.Keep;
        second.process.Start();
        second.process.BeginOutputReadLine();
        second.process.BeginErrorReadLine();
        try
        {
            await second.WaitUntilItAnswersAsync();
        }
        catch
        {
            await second.DisposeAsync();
            throw;
        }

        return second;
    }

    public async ValueTask DisposeAsync()
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }

        process.Dispose();
    }

    private static ProcessStartInfo CommandOf(CustomResourceSnapshot first, Uri address)
    {
        ProcessStartInfo command = new(Property<string>(first, "executable.path"))
        {
            WorkingDirectory = Property<string>(first, "executable.workDir"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in Property<IEnumerable<string>>(first, "executable.args"))
        {
            command.ArgumentList.Add(argument);
        }

        foreach (var variable in first.EnvironmentVariables.Where(variable => variable.Value is not null))
        {
            command.Environment[variable.Name] = variable.Value;
        }

        command.Environment["ASPNETCORE_URLS"] = address.ToString();
        command.Environment.Remove("ASPNETCORE_HTTPS_PORT");

        return command;
    }

    private static T Property<T>(CustomResourceSnapshot snapshot, string name) =>
        snapshot.Properties.FirstOrDefault(property => property.Name == name)?.Value is T value
            ? value
            : throw new InvalidOperationException(
                $"The snapshot has no usable '{name}'. It has: "
                + string.Join(", ", snapshot.Properties.Select(property => $"{property.Name} ({property.Value?.GetType().Name})")));

    private static int FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();

        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void Keep(object sender, DataReceivedEventArgs line)
    {
        if (line.Data is null)
        {
            return;
        }

        log.Enqueue(line.Data);
        while (log.Count > KeptLines)
        {
            log.TryDequeue(out _);
        }
    }

    private async Task WaitUntilItAnswersAsync()
    {
        using HttpClient client = new() { BaseAddress = Address, Timeout = TimeSpan.FromSeconds(5) };
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < StartDeadline && !process.HasExited)
        {
            try
            {
                using var answer = await client.GetAsync("/alive");
                if (answer.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
            {
                // Not listening yet.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new InvalidOperationException(
            $"The second instance did not answer at {Address} within {waited.Elapsed.TotalSeconds:F0} s"
            + $"{(process.HasExited ? $" and exited with {process.ExitCode}" : string.Empty)}. Its last lines:"
            + Environment.NewLine + string.Join(Environment.NewLine, log));
    }
}
