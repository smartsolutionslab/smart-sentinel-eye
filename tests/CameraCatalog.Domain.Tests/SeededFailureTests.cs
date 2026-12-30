namespace SmartSentinelEye.CameraCatalog.Domain.Tests;

public class SeededFailureTests
{
    [Fact]
    public void Seeded_failure_inside_the_selection() => true.ShouldBeFalse();
}
