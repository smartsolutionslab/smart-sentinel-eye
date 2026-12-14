using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    private static readonly TimeSpan RacedKeyTimeout = TimeSpan.FromSeconds(10);

    private static DbUpdateException DuplicateKey(string constraintName) =>
        new(
            "An error occurred while saving the entity changes.",
            new PostgresException(
                "duplicate key value violates unique constraint",
                severity: "ERROR",
                invariantSeverity: "ERROR",
                sqlState: PostgresErrorCodes.UniqueViolation,
                constraintName: constraintName));

    [Fact]
    public async Task A_single_store_refused_by_the_event_key_is_acknowledged_as_stored_on_that_attempt()
    {
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("raced", completion))
        {
            SaveFailures =
            [
                new InvalidOperationException("scripted batch failure"),
                DuplicateKey("pk_event_keys"),
            ],
            Window = TimeSpan.FromSeconds(30),
        };

        await harness.RunUntilAsync(() => completion.Stored == 1, RacedKeyTimeout);

        completion.Stored.ShouldBe(1);
        harness.DeadLetters.ShouldBeEmpty();
        harness.Attempts.ShouldBe(2, "the refused single store was acknowledged, not carried into a third attempt");
        harness.StoredEvents.ShouldBeEmpty("the other writer's copy is the one that exists");
    }

    [Fact]
    public async Task A_unique_violation_on_another_constraint_is_still_carried_and_retried()
    {
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("other", completion))
        {
            SaveFailures =
            [
                new InvalidOperationException("scripted batch failure"),
                DuplicateKey("events_pkey"),
            ],
            Window = TimeSpan.FromSeconds(30),
        };

        await harness.RunUntilAsync(() => completion.Stored == 1, RacedKeyTimeout);

        harness.Attempts.ShouldBe(3, "carried after the refusal, and acknowledged only once the retry stored it");
        completion.Stored.ShouldBe(1);
        harness.StoredEvents.ShouldHaveSingleItem();
        harness.DeadLetters.ShouldBeEmpty();
    }
}
