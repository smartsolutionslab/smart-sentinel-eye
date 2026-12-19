using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
public sealed partial class RequestLogVariableIsolationTests
{
    // Assembled from parts so that this file does not match its own scan.
    private const string Setter = "SetEnvironment" + "Variable";
    private const string VariableName = "INTEGRATION_" + "REQUEST_LOG";
    private const string VariableConstant = "RequestLogSink." + "EnvironmentVariable";

    [Fact]
    public void Every_test_class_that_sets_the_request_log_variable_runs_in_a_collection_that_disables_parallelization()
    {
        var offenders = ClassesSettingTheVariable()
            .Where(type => !RunsUnparallelised(type))
            .Select(type => type.Name)
            .Order()
            .ToList();

        offenders.ShouldBeEmpty(
            $"these classes set {VariableName} for the whole process but are not in a [CollectionDefinition(DisableParallelization = true)] collection: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void The_scan_finds_the_classes_that_set_the_variable_and_ignores_a_mention_in_a_comment()
    {
        var names = ClassesSettingTheVariable().Select(type => type.Name).ToList();

        names.ShouldContain(nameof(RequestLogSinkTests));
        names.ShouldContain(nameof(RequestLogControlFindingsTests));
        names.ShouldNotContain(nameof(RequestLogVariableIsolationTests));
        SettingSources("// Environment." + Setter + "(" + VariableConstant + ", value);").ShouldBeFalse();
        SettingSources("/* Environment." + Setter + "(\"" + VariableName + "\", value); */ class A;").ShouldBeFalse();
        SettingSources("Environment." + Setter + "(\"" + VariableName + "\", value);").ShouldBeTrue();
    }

    private static bool RunsUnparallelised(Type type)
    {
        var name = NameOf<CollectionAttribute>(type);
        if (name is null)
        {
            return false;
        }

        return type.Assembly.GetTypes()
            .Where(candidate => NameOf<CollectionDefinitionAttribute>(candidate) == name)
            .Any(candidate => candidate.GetCustomAttribute<CollectionDefinitionAttribute>()!.DisableParallelization);
    }

    private static string? NameOf<TAttribute>(Type type)
        where TAttribute : Attribute =>
        type.GetCustomAttributesData()
            .Where(data => data.AttributeType == typeof(TAttribute))
            .Select(data => data.ConstructorArguments.FirstOrDefault().Value as string)
            .FirstOrDefault();

    private static List<Type> ClassesSettingTheVariable()
    {
        var assembly = typeof(RequestLogVariableIsolationTests).Assembly;
        var sources = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "tests", "Integration.Tests"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(file => SettingSources(File.ReadAllText(file)))
            .ToList();

        return sources
            .SelectMany(file => ClassName().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value))
            .Select(name => assembly.GetTypes().FirstOrDefault(type => type.Name == name && !type.IsNested))
            .OfType<Type>()
            .Distinct()
            .ToList();
    }

    private static bool SettingSources(string source)
    {
        var code = Comments().Replace(source, string.Empty);
        return Regex.IsMatch(code, Setter + @"\(\s*(" + Regex.Escape(VariableConstant) + "|\"" + VariableName + "\")");
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? candidate = new(AppContext.BaseDirectory);
        while (candidate is not null && !File.Exists(Path.Combine(candidate.FullName, "SmartSentinelEye.slnx")))
        {
            candidate = candidate.Parent;
        }

        return candidate?.FullName
            ?? throw new InvalidOperationException($"could not locate the repository root above {AppContext.BaseDirectory}");
    }

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"\bclass\s+(\w+)")]
    private static partial Regex ClassName();
}
