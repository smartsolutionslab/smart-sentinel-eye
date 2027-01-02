using Microsoft.Extensions.Logging;
using SmartSentinelEye.Tests.Common.Fakes;

namespace SmartSentinelEye.Tests.Common;

public class CapturingLoggerTests
{
    private readonly CapturingLogger<CapturingLoggerTests> logger = new();

    [Fact]
    public void An_entry_keeps_what_was_logged()
    {
        InvalidOperationException failure = new("unreachable");

        Write(LogLevel.Warning, new EventId(7, "CameraLost"), failure, ("Camera", "line-4"));

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.EventId.Name.ShouldBe("CameraLost");
        entry.Message.ShouldBe("rendered CameraLost");
        entry.Exception.ShouldBeSameAs(failure);
        entry.Field("Camera").ShouldBe("line-4");
    }

    [Fact]
    public void The_message_template_is_not_a_field()
    {
        Write(LogLevel.Information, new EventId(1, "Any"), null, ("Camera", "line-4"), ("{OriginalFormat}", "{Camera}"));

        logger.Entries.ShouldHaveSingleItem().Fields.Keys.ShouldBe(["Camera"]);
    }

    [Fact]
    public void A_field_the_entry_does_not_carry_reads_as_null()
    {
        Write(LogLevel.Information, new EventId(1, "Any"), null);

        logger.Entries.ShouldHaveSingleItem().Field("Camera").ShouldBeNull();
    }

    [Fact]
    public void Entries_are_found_by_the_name_of_their_event()
    {
        Write(LogLevel.Information, new EventId(1, "First"), null);
        Write(LogLevel.Information, new EventId(2, "Second"), null);

        logger.Named("Second").ShouldHaveSingleItem().EventId.Id.ShouldBe(2);
        logger.Named("Third").ShouldBeEmpty();
    }

    [Fact]
    public void A_list_already_taken_does_not_grow()
    {
        var before = logger.Entries;

        Write(LogLevel.Information, new EventId(1, "Any"), null);

        before.ShouldBeEmpty();
        logger.Entries.Count.ShouldBe(1);
    }

    private void Write(
        LogLevel level, EventId eventId, Exception? exception, params (string Name, object? Value)[] fields)
    {
        List<KeyValuePair<string, object?>> state = [.. fields.Select(field => KeyValuePair.Create(field.Name, field.Value))];

        logger.Log(level, eventId, state, exception, (_, _) => $"rendered {eventId.Name}");
    }
}
