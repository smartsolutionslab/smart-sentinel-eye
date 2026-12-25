using SmartSentinelEye.EventIngestion.Application.Ingress;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    [Fact]
    public async Task A_refused_delivery_that_arrives_again_is_released_without_a_second_dead_letter()
    {
        RecordingCompletion original = new();
        RecordingCompletion redelivered = new();
        var first = Skewed(original);
        BoundedIngestChannel channel = new(capacity: 10);
        await channel.WriteAsync(first, CancellationToken.None);
        Harness harness = new() { ChannelOverride = channel };

        await harness.RunUntilAsync(
            () => redelivered.Abandoned == 1,
            TimeSpan.FromSeconds(10),
            async () =>
            {
                while (original.Abandoned == 0)
                {
                    await Task.Delay(10, CancellationToken.None);
                }

                await channel.WriteAsync(new IngestDelivery(first.Envelope, redelivered), CancellationToken.None);
            });

        redelivered.Abandoned.ShouldBe(1);
        harness.SavedDeadLetters.ShouldHaveSingleItem().Event.ShouldBe(first.Envelope.Identifier);
    }

    [Fact]
    public async Task A_dead_letter_that_committed_before_its_save_failed_is_not_written_again()
    {
        RecordingCompletion completion = new();
        Harness harness = new(Skewed(completion)) { FirstDeadLetterCommitReportsFailure = true };

        await harness.RunUntilAsync(() => completion.Abandoned == 1, TimeSpan.FromSeconds(10));

        completion.Abandoned.ShouldBe(1);
        harness.SavedDeadLetters.ShouldHaveSingleItem();
    }
}
