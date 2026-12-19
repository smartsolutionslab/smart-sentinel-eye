namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

// The request-log variable is process-wide, so a test that sets it must not overlap a test whose recorder reads it.
[CollectionDefinition(Name, DisableParallelization = true)]
public class RequestLogVariableIsolation
{
    public const string Name = "RequestLogVariable";

    protected RequestLogVariableIsolation()
    {
    }
}
