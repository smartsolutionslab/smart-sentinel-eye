using SmartSentinelEye.LayoutComposition.Infrastructure.Persistence;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

public class WallSwitchRequestReceiptRetentionTests
{
    [Fact]
    public void A_wall_switch_receipt_is_kept_for_28_days() =>
        WallSwitchRequestReceiptSweepHostedService.Retention.ShouldBe(TimeSpan.FromDays(28));
}
