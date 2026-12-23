using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

/// <summary>
/// The text PostgreSQL returns for a <c>jsonb</c> column is longer than the text
/// that was accepted: it adds spaces and writes exponents out.
/// </summary>
public class StoredPayloadReadTests
{
    [Fact]
    public void A_stored_payload_that_grew_past_the_ingest_limit_is_still_readable()
    {
        var stored = $"[{string.Join(", ", Enumerable.Repeat("1", 32_000))}]";
        Encoding.UTF8.GetByteCount(stored).ShouldBeGreaterThan(Payload.MaximumBytes);

        ReadFromStore(stored).Value.ShouldBe(stored.Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void A_stored_payload_that_ingest_would_refuse_today_is_still_readable()
    {
        var stored = $"[1{new string('0', 400)}]";
        Should.Throw<ArgumentException>(() => Payload.From(stored));

        ReadFromStore(stored).Value.ShouldBe(stored);
    }

    [Fact]
    public void A_stored_payload_is_read_back_in_the_form_ingest_writes()
    {
        const string stored = """{"k": "é<&+", "n": [1.50, -0.0]}""";

        ReadFromStore(stored).Value.ShouldBe(Payload.From(stored).Value);
    }

    private static Payload ReadFromStore(string stored)
    {
        var options = new DbContextOptionsBuilder<EventIngestionDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused;Password=unused")
            .Options;
        using EventIngestionDbContext context = new(options);
        var converter = context.Model.FindEntityType(typeof(EventAggregate))
            .ShouldNotBeNull()
            .FindProperty(nameof(EventAggregate.Payload))
            .ShouldNotBeNull()
            .GetValueConverter()
            .ShouldNotBeNull();

        return converter.ConvertFromProvider(stored).ShouldBeOfType<Payload>();
    }
}
