using System.Reflection;
using Xunit.Sdk;

[assembly: SmartSentinelEye.Integration.Tests.Fixtures.RequestLog.RecordRequestsPerTest]

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class RecordRequestsPerTestAttribute : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest)
    {
    }

    public override void After(MethodInfo methodUnderTest)
    {
    }
}
