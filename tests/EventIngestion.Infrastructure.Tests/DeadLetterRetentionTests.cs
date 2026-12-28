using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class DeadLetterRetentionTests
{
    [Fact]
    public void A_dead_letter_is_kept_for_90_days() =>
        DeadLetterSweepHostedService.Retention.ShouldBe(TimeSpan.FromDays(90));
}
