using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.EventIngestion.Domain.Event;

/// <summary>
/// Opaque JSON payload carried inside every ingested event
/// (spec 006 FR-005). Validated only for "is valid JSON" and "≤ 64 KB
/// of UTF-8, as sent or compacted, whichever is smaller". Schema is the producer's
/// contract with downstream consumers; EventIngestion does not look
/// inside.
/// </summary>
public sealed record Payload : IValueObject<string>
{
    public const int MaximumBytes = 64 * 1024;

    // The span of a double, which is what every reader of a payload parses a number into, and well inside what jsonb holds.
    private const int MaximumIntegerDigits = 309;
    private const int MaximumFractionDigits = 1_074;

    // jsonb writes exponents out in full, so a few bytes can come back as a thousand, for every row of a listed page.
    private const int MaximumWrittenOutBytes = 2 * MaximumBytes;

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
        // The writer escapes non-ASCII and quotes; the sent text carries indentation. Neither alone should refuse.
        var size = Math.Min(JsonMarshal.GetRawUtf8Value(document.RootElement).Length, (int)buffer.Length);
        if (size > MaximumBytes)
        {
            throw new ArgumentException(
                $"Payload must be no more than {MaximumBytes} bytes; got {size}.",
                nameof(document));
        }
        EnsureStorable(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), size, nameof(document));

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
        string rawJson;
        try
        {
            rawJson = element.GetRawText();
        }
        catch (InvalidOperationException ex)
        {
            // Parsing accepts such bytes; only reading them as text fails.
            throw new ArgumentException("Payload is not valid UTF-8.", nameof(element), ex);
        }
        return From(rawJson);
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

    // Persistence read only: jsonb returns longer text than was accepted, so the ingest checks do not hold for it.
    // Every write goes through From.
    public static Payload FromStored(string storedJson)
    {
        Ensure.That(storedJson).IsNotNull();
        using var document = JsonDocument.Parse(storedJson);

        return new Payload(JsonSerializer.Serialize(document.RootElement));
    }

    // jsonb refuses U+0000 and extreme numbers, and would do so again on every retry.
    private static void EnsureStorable(ReadOnlySpan<byte> canonicalJson, int size, string parameterName)
    {
        long writtenOutBytes = size;
        Utf8JsonReader reader = new(canonicalJson);
        while (reader.Read())
        {
            if (reader.ValueIsEscaped && reader.GetString()!.Contains('\0', StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "Payload must not contain the character U+0000: the event store cannot hold it.", parameterName);
            }

            if (reader.TokenType == JsonTokenType.Number)
            {
                writtenOutBytes += GrowthWhenWrittenOut(reader.ValueSpan, parameterName);
            }
        }

        if (writtenOutBytes > MaximumWrittenOutBytes)
        {
            throw new ArgumentException(
                $"Payload must be no more than {MaximumWrittenOutBytes} bytes with its numbers written out; "
                + $"got {writtenOutBytes}.",
                parameterName);
        }
    }

    private static long GrowthWhenWrittenOut(ReadOnlySpan<byte> number, string parameterName)
    {
        var exponentMark = number.IndexOfAny((byte)'e', (byte)'E');
        var mantissa = exponentMark < 0 ? number : number[..exponentMark];
        var exponent = 0;
        if (exponentMark >= 0
            && !int.TryParse(
                number[(exponentMark + 1)..],
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out exponent))
        {
            throw OutsideDoubleRange(parameterName);
        }

        var point = mantissa.IndexOf((byte)'.');
        var sign = mantissa[0] == (byte)'-' ? 1 : 0;
        var integerDigits = (long)(point < 0 ? mantissa.Length : point) - sign + exponent;
        var fractionDigits = (long)(point < 0 ? 0 : mantissa.Length - point - 1) - exponent;
        if (integerDigits > MaximumIntegerDigits || fractionDigits > MaximumFractionDigits)
        {
            throw OutsideDoubleRange(parameterName);
        }

        var writtenOut = sign + Math.Max(1, integerDigits) + (fractionDigits > 0 ? 1 + fractionDigits : 0);
        return Math.Max(0, writtenOut - number.Length);
    }

    private static ArgumentException OutsideDoubleRange(string parameterName) =>
        new("Payload contains a number outside the range of a double.", parameterName);

    public sealed override string ToString() => Value;
}
