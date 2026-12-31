using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// A store of a test's own, started from the image the AppHost names: the one of the shared stack
/// must not die in the middle of other tests.
/// </summary>
internal sealed class StoreContainer : IAsyncDisposable
{
    public const string AccessKey = "full-access";
    public const string SecretKey = "only-for-this-test";

    private const string DataDirectory = "/mnt";

    private readonly string name;

    private StoreContainer(string name, string address)
    {
        this.name = name;
        Address = address;
    }

    public string Address { get; }

    public static async Task<StoreContainer> StartAsync()
    {
        // A fixed port: one that Docker picks would change when the container starts again.
        var port = FreePort();
        StoreContainer container = new($"sse-test-store-{Guid.NewGuid():N}", $"http://127.0.0.1:{port}");
        try
        {
            await container.RunAsync(port);
            return container;
        }
        catch
        {
            await container.DisposeAsync();
            throw;
        }
    }

    private async Task RunAsync(int port)
    {
        await DockerAsync(
            "run", "--detach", "--name", name, "--publish", $"127.0.0.1:{port}:7070",
            "--env", $"ROOT_ACCESS_KEY_ID={AccessKey}", "--env", $"ROOT_SECRET_ACCESS_KEY={SecretKey}",
            await ImageAsync(), "--iam-dir", "/tmp", "--health", "/health", "posix", "--fsync", DataDirectory);
        await WaitUntilHealthyAsync();
    }

    public async Task KillAndStartAgainAsync()
    {
        await DockerAsync("kill", "--signal", "KILL", name);
        await DockerAsync("start", name);
        await WaitUntilHealthyAsync();
    }

    public Task AddAccountAsync(string accessKey, string secretKey) =>
        DockerAsync(
            "exec", name, "versitygw", "admin", "--access", AccessKey, "--secret", SecretKey,
            "--endpoint-url", "http://127.0.0.1:7070", "create-user",
            "--access", accessKey, "--secret", secretKey, "--role", "user");

    /// <summary>What a backup that drops extended attributes leaves after a restore.</summary>
    public Task DropExtendedAttributesAsync(string bucket, string key)
    {
        var file = $"{DataDirectory}/{bucket}/{key}";
        return DockerAsync("exec", name, "sh", "-c", $"cat '{file}' > /tmp/copy && rm '{file}' && cat /tmp/copy > '{file}'");
    }

    /// <summary>What a damaged filesystem leaves: a shorter file that keeps its extended attributes.</summary>
    public Task CutOffAsync(string bucket, string key, int bytes) =>
        DockerAsync(
            "exec",
            name,
            "truncate",
            "-s",
            bytes.ToString(CultureInfo.InvariantCulture),
            $"{DataDirectory}/{bucket}/{key}");

    public async ValueTask DisposeAsync() => await DockerAsync("rm", "--force", "--volumes", name);

    private static async Task<string> ImageAsync()
    {
        using var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.SmartSentinelEye_AppHost>();
        var image = builder.Resources
            .Single(resource => resource.Name == "object-store")
            .Annotations.OfType<ContainerImageAnnotation>()
            .Single();
        return $"{image.Image}:{image.Tag}";
    }

    private static int FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task DockerAsync(params string[] arguments)
    {
        ProcessStartInfo start = new("docker", arguments) { RedirectStandardError = true, RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"docker {arguments[0]} failed: {await error}{await output}");
        }
    }

    private async Task WaitUntilHealthyAsync()
    {
        using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(2) };
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(60);
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using var answer = await client.GetAsync(new Uri($"{Address}/health"));
                if (answer.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                // Not up yet.
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"{name} did not become healthy within 60 seconds");
    }
}
