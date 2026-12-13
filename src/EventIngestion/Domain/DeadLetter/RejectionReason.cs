using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.EventIngestion.Domain.DeadLetter;

/// <summary>
/// Why a delivery was rejected, in terms an operator can post-mortem.
/// </summary>
public sealed record RejectionReason : StringValueObject
{
    /// <summary>
    /// Matches the column width in the EF configuration. The two must agree: a
    /// bound narrower than its column refuses values the database would accept,
    /// and a wider one hands Postgres a write it will reject.
    /// </summary>
    public const int MaximumLength = 512;

    private RejectionReason(string value)
        : base(value)
    {
    }

    public static RejectionReason From(string value)
    {
        Ensure.That(value, nameof(value))
            .IsNotNullOrWhiteSpace()
            .HasMaxLength(MaximumLength);

        return new RejectionReason(value);
    }

    /// <summary>
    /// Builds a reason from text this system did not author, such as a parser
    /// message that quotes the payload, so the rejected delivery is still
    /// recorded.
    ///
    /// <para>
    /// PostgreSQL <c>text</c> refuses U+0000, so each one is written as the six
    /// characters <c>\u0000</c>. The result is then clipped to
    /// <see cref="MaximumLength"/> without splitting a surrogate pair. Separate
    /// from <see cref="From"/> because shortening a caller's value is right only
    /// for foreign input.
    /// </para>
    /// </summary>
    public static RejectionReason Truncating(string value)
    {
        Ensure.That(value, nameof(value)).IsNotNullOrWhiteSpace();

        var text = value.Replace("\0", "\\u0000", StringComparison.Ordinal);
        if (text.Length <= MaximumLength)
        {
            return new RejectionReason(text);
        }

        var cut = char.IsHighSurrogate(text[MaximumLength - 1]) ? MaximumLength - 1 : MaximumLength;

        return new RejectionReason(text[..cut]);
    }
}
