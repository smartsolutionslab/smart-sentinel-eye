namespace SmartSentinelEye.Shared.Kernel.Tests;

public class SeededFailureTests
{
    [Fact]
    public void The_seeded_unit_failure_turns_the_backend_job_red()
    {
        1.ShouldBe(2);
    }
}
