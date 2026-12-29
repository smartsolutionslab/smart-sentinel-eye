using System.Text.RegularExpressions;

namespace SmartSentinelEye.Architecture.Tests;

public partial class MosquittoProductionConfigTests
{
    private static readonly string[] Production = ["deploy", "helm", "mosquitto", "files", "mosquitto.conf"];
    private static readonly string[] Development = ["src", "AppHost", "mosquitto", "mosquitto.conf"];

    [Theory]
    [InlineData("max_inflight_messages")]
    [InlineData("max_queued_messages")]
    [InlineData("max_queued_bytes")]
    [InlineData("message_size_limit")]
    [InlineData("memory_limit")]
    [InlineData("autosave_interval")]
    [InlineData("persistence")]
    [InlineData("allow_anonymous")]
    [InlineData("plugin")]
    [InlineData("plugin_opt_jwt_realm_path")]
    public void The_production_broker_runs_with_the_value_development_is_tested_with(string setting)
    {
        var production = Values(Production, setting);

        production.ShouldHaveSingleItem();
        production.ShouldBe(Values(Development, setting));
    }

    [Fact]
    public void The_production_broker_listens_on_the_TLS_port_only()
    {
        Values(Production, "listener").ShouldBe(["8883"]);
        Values(Production, "certfile").ShouldHaveSingleItem();
        Values(Production, "keyfile").ShouldHaveSingleItem();
        Values(Production, "port").ShouldBeEmpty();
    }

    [Fact]
    public void The_production_broker_knows_no_passwords() =>
        Values(Production, "password_file").ShouldBeEmpty();

    [Fact]
    public void The_production_broker_logs_errors_warnings_and_notices() =>
        Values(Production, "log_type").ShouldBe(["error", "warning", "notice"]);

    private static string[] Values(string[] path, string setting) =>
    [
        .. File.ReadAllLines(Path.Combine([RepositorySource.Root().FullName, .. path]))
            .Select(line => Setting().Match(line))
            .Where(match => match.Success && match.Groups["name"].Value == setting)
            .Select(match => match.Groups["value"].Value),
    ];

    [GeneratedRegex(@"^\s*(?<name>[a-z_]+)\s+(?<value>\S+)")]
    private static partial Regex Setting();
}
