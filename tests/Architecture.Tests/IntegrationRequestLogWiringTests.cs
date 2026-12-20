using System.Text.RegularExpressions;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// Guards that an integration shard cannot go green without a request log, and that the log it writes is uploaded.
/// A shard that wrote nothing would reach the comparison as "unlogged" for every test, indistinguishable from a
/// recorder that was never installed. Reads <c>ci.yml</c> as text, like <see cref="IntegrationTestSelectionTests"/>.
/// </summary>
public partial class IntegrationRequestLogWiringTests
{
    private const string Workflow = ".github/workflows/ci.yml";
    private const string Variable = "INTEGRATION_REQUEST_LOG";

    [Fact]
    public void The_integration_shard_step_fails_when_the_request_log_is_missing_or_empty_after_dotnet_test()
    {
        var step = IntegrationStep();

        var testEnds = EndOfDotnetTest(step);
        var check = step.Skip(testEnds + 1).Any(line => NonEmptyCheck().IsMatch(line));

        check.ShouldBeTrue(
            $"{Workflow}'s integration shard step exports {Variable} and runs dotnet test, but no later line tests that the file exists and is "
            + "non-empty (for example `test -s \"$INTEGRATION_REQUEST_LOG\"`), so a shard with no request log would pass.");
    }

    [Fact]
    public void The_check_does_not_mask_a_failing_test_run()
    {
        var step = string.Join('\n', IntegrationStep());

        step.ShouldNotContain("|| true", Case.Sensitive, "a check placed after `|| true` would hide a failing dotnet test.");
        step.ShouldNotContain("set +e", Case.Sensitive);
    }

    // Guard, green today.
    [Fact]
    public void The_exported_request_log_path_lies_under_the_upload_glob()
    {
        var export = IntegrationStep().Select(line => ExportedPath().Match(line)).First(match => match.Success).Groups["path"].Value;
        var relative = export
            .Replace("$GITHUB_WORKSPACE/", string.Empty, StringComparison.Ordinal)
            .Replace("${{ matrix.shard }}", "1", StringComparison.Ordinal);

        var globs = WorkflowLines().Where(line => line.Contains("request-log", StringComparison.Ordinal) && line.TrimStart().StartsWith("**/", StringComparison.Ordinal))
            .Select(line => line.Trim())
            .ToList();

        globs.ShouldNotBeEmpty($"{Workflow} has no upload glob naming the request-log directory.");
        globs.ShouldContain(
            glob => GlobToRegex(glob).IsMatch(relative),
            $"the exported path {relative} matches none of the upload globs: {string.Join(", ", globs)}");
    }

    private static string[] IntegrationStep()
    {
        var lines = WorkflowLines();
        var start = Array.FindIndex(lines, line => line.Contains($"export {Variable}=", StringComparison.Ordinal));
        start.ShouldBeGreaterThanOrEqualTo(0, $"{Workflow} exports no {Variable}.");

        var from = Array.FindLastIndex(lines, start, line => StepStart().IsMatch(line));
        var next = Array.FindIndex(lines, start, line => StepStart().IsMatch(line));

        return lines[from..(next < 0 ? lines.Length : next)];
    }

    private static int EndOfDotnetTest(string[] step)
    {
        var first = Array.FindIndex(step, line => line.Contains("dotnet test", StringComparison.Ordinal));
        first.ShouldBeGreaterThanOrEqualTo(0, "the integration shard step runs no dotnet test.");

        var last = first;
        while (last < step.Length - 1 && step[last].TrimEnd().EndsWith('\\'))
        {
            last++;
        }

        return last;
    }

    private static Regex GlobToRegex(string glob)
    {
        var pattern = Regex.Escape(glob)
            .Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal);

        return new Regex($"^{pattern}$", RegexOptions.None, TimeSpan.FromSeconds(5));
    }

    private static string[] WorkflowLines() => File.ReadAllText(WorkflowPath()).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static string WorkflowPath()
    {
        DirectoryInfo? candidate = new(AppContext.BaseDirectory);
        while (candidate is not null && !File.Exists(Path.Combine(candidate.FullName, "SmartSentinelEye.slnx")))
        {
            candidate = candidate.Parent;
        }

        return Path.Combine([candidate?.FullName ?? throw new InvalidOperationException("repository root not found"), .. Workflow.Split('/')]);
    }

    [GeneratedRegex(@"^\s*-\s+(name|uses|run):", RegexOptions.None, 5000)]
    private static partial Regex StepStart();

    [GeneratedRegex(@"^\s*(test\s+-s|\[\[?\s+-s)\s+""?\$\{?" + Variable + @"\}?""?", RegexOptions.None, 5000)]
    private static partial Regex NonEmptyCheck();

    [GeneratedRegex(@"export\s+" + Variable + @"=""(?<path>[^""]+)""", RegexOptions.None, 5000)]
    private static partial Regex ExportedPath();
}
