using System.Text;
using System.Text.Json;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.EventIngestion.Domain.Event;

/// <summary>
/// Opaque JSON payload carried inside every ingested event
/// (spec 006 FR-005). Validated only for "is valid JSON" and "≤ 64 KB
/// when canonical-form encoded as UTF-8". Schema is the producer's
/// contract with downstream consumers; EventIngestion does not look
/// inside.
/// </summary>
public sealed record Payload : IValueObject<string>
{
    public const int MaximumBytes = 64 * 1024;

    public string Value { get; }

    private Payload(string canonicalJson) => Value = canonicalJson;

    /// <summary>Builds a Payload from a parsed <see cref="JsonDocument"/>.</summary>
    public static Payload From(JsonDocument document)
    {
        Ensure.That(document).IsNotNull();
        using MemoryStream buffer = new();
        try
        {
            using Utf8JsonWriter writer = new(buffer);
            document.WriteTo(writer);
        }
        catch (InvalidOperationException ex)
        {
            throw new ArgumentException(
                "Payload contains half a surrogate pair, which is not text.", nameof(document), ex);
        }
        if (buffer.Length > MaximumBytes)
        {
            throw new ArgumentException(
                $"Payload must be no more than {MaximumBytes} bytes; got {buffer.Length}.",
                nameof(document));
        }
        if (ContainsNullCharacter(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)))
        {
            throw new ArgumentException(
                "Payload must not contain the character U+0000: the event store cannot hold it.", nameof(document));
        }
        return new Payload(Encoding.UTF8.GetString(buffer.ToArray()));
    }

    /// <summary>
    /// Builds a Payload from a <see cref="JsonElement"/> already located inside
    /// a deserialized envelope (spec 173 / #2203). <c>Undefined</c> is the shape
    /// an omitted JSON property deserializes to — not a JSON value — and is
    /// rejected here rather than left to throw <see cref="InvalidOperationException"/>
    /// out of <see cref="JsonElement.GetRawText"/> at the call site, uncaught.
    /// Every other <see cref="JsonValueKind"/>, including <c>Null</c> and every
    /// scalar, is a value and is accepted, exactly as <see cref="From(string)"/>
    /// already requires.
    /// </summary>
    public static Payload From(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
        {
            throw new ArgumentException(
                "Payload is missing: the \"payload\" property was not present.",
                nameof(element));
        }
        return From(element.GetRawText());
    }

    /// <summary>Parses raw JSON text into a Payload (rejects malformed JSON).</summary>
    public static Payload From(string rawJson)
    {
        Ensure.That(rawJson).IsNotNull();
        if (Encoding.UTF8.GetByteCount(rawJson) > MaximumBytes)
        {
            throw new ArgumentException(
                $"Payload must be no more than {MaximumBytes} bytes.", nameof(rawJson));
        }
        try
        {
            using var parsed = JsonDocument.Parse(rawJson);
            return From(parsed);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException(
                "Payload is not valid JSON: " + ex.Message, nameof(rawJson), ex);
        }
    }

    // PostgreSQL's jsonb refuses the escape, and would do so again on every retry.
    private static bool ContainsNullCharacter(ReadOnlySpan<byte> canonicalJson)
    {
        Utf8JsonReader reader = new(canonicalJson);
        while (reader.Read())
        {
            if (reader.ValueIsEscaped && reader.GetString()!.Contains('\0', StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public sealed override string ToString() => Value;
}
