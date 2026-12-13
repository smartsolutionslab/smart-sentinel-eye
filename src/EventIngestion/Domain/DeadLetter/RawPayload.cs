using System.Text;
using System.Text.Unicode;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.EventIngestion.Domain.DeadLetter;

/// <summary>
/// The body of a rejected delivery, captured so an operator can post-mortem it
/// without a redeploy: verbatim when it is text, and base64 behind a marker
/// otherwise.
///
/// <para>
/// <b>Deliberately unbounded and unparsed.</b> ADR-0139 exempts captured
/// payloads from being interpreted — the column is <c>text</c>, and an invented
/// ceiling would destroy the evidence in precisely the cases most worth keeping,
/// since an oversized message is itself a common cause of rejection.
/// </para>
///
/// <para>
/// Not trimmed either. Leading and trailing whitespace can be the defect under
/// investigation, and a dead letter that quietly differs from what arrived is
/// not evidence.
/// </para>
///
/// <para>
/// <b>Empty is allowed</b>, matching <c>Capture</c>'s existing <c>IsNotNull()</c>
/// guard. An earlier draft of this type refused emptiness on the reasoning that
/// an empty payload discards the evidence. That is backwards: the topic and the
/// rejection reason are the evidence, and an empty body is itself a finding.
/// It is also reachable: a zero-length MQTT delivery is exactly the sort of
/// malformed message that gets rejected, so <see cref="FromBody"/> must accept
/// it. The invariant would have suppressed the evidence it was meant to protect.
/// </para>
///
/// <para>
/// <see cref="FromBody"/> keeps text verbatim but encodes any other body as
/// base64 behind <see cref="Base64Marker"/>: PostgreSQL <c>text</c> holds neither
/// U+0000 nor invalid UTF-8, and the marker keeps the stored value unambiguous.
/// </para>
///
/// <para>
/// What the type does add is distinctness: <c>Capture</c> took topic, payload
/// and error as three adjacent strings, and transposing any two compiled
/// cleanly.
/// </para>
/// </summary>
public sealed record RawPayload : StringValueObject
{
    public const string Base64Marker = "base64:";

    private static readonly byte[] Base64MarkerBytes = Encoding.UTF8.GetBytes(Base64Marker);

    private RawPayload(string value)
        : base(value)
    {
    }

    public static RawPayload From(string value)
    {
        Ensure.That(value, nameof(value)).IsNotNull();

        return new RawPayload(value);
    }

    public static RawPayload FromBody(ReadOnlySpan<byte> body)
    {
        var isText = Utf8.IsValid(body)
            && body.IndexOf((byte)0) < 0
            && !body.StartsWith(Base64MarkerBytes);

        return new RawPayload(isText
            ? Encoding.UTF8.GetString(body)
            : Base64Marker + Convert.ToBase64String(body));
    }
}
