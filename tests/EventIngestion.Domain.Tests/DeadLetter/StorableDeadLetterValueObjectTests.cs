using System.Text;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;

namespace SmartSentinelEye.EventIngestion.Domain.Tests.DeadLetter;

public class StorableDeadLetterValueObjectTests
{
    [Theory]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("  padded  ")]
    [InlineData("héllo ✓")]
    public void A_body_that_is_utf8_text_without_nul_is_captured_verbatim(string text)
    {
        var payload = RawPayload.FromBody(Encoding.UTF8.GetBytes(text));

        payload.Value.ShouldBe(text);
    }

    [Fact]
    public void A_body_containing_a_nul_byte_is_captured_as_base64_behind_the_marker()
    {
        byte[] body = [0x08, 0x00, 0x12, 0x05];

        var payload = RawPayload.FromBody(body);

        payload.Value.ShouldBe("base64:CAASBQ==");
        Convert.FromBase64String(payload.Value["base64:".Length..]).ShouldBe(body);
    }

    [Fact]
    public void A_body_that_is_not_valid_utf8_is_captured_as_base64_rather_than_replaced()
    {
        byte[] body = [0xC3, 0x28];

        var payload = RawPayload.FromBody(body);

        payload.Value.ShouldBe("base64:wyg=");
    }

    [Fact]
    public void A_nul_as_the_last_byte_still_makes_the_body_base64()
    {
        var payload = RawPayload.FromBody("abc\0"u8);

        payload.Value.ShouldBe("base64:YWJjAA==");
    }

    [Fact]
    public void A_text_body_that_starts_with_the_marker_is_encoded_so_the_marker_is_never_ambiguous()
    {
        var payload = RawPayload.FromBody("base64:abc"u8);

        payload.Value.ShouldBe("base64:YmFzZTY0OmFiYw==");
    }

    [Fact]
    public void A_topic_within_the_column_is_kept_exactly()
    {
        var topic = new string('t', 256);

        var delivery = DeliveryTopic.Truncating(topic);

        delivery.Value.ShouldBe(topic);
    }

    [Fact]
    public void A_topic_longer_than_the_column_is_cut_to_fit_and_marked()
    {
        var topic = "fab/hamburg/plc/" + new string('d', 300);

        var delivery = DeliveryTopic.Truncating(topic);

        delivery.Value.Length.ShouldBe(256);
        delivery.Value.ShouldBe(topic[..255] + "…");
    }

    [Fact]
    public void A_topic_cut_never_splits_a_surrogate_pair()
    {
        var topic = new string('a', 254) + "😀" + new string('b', 50);

        var delivery = DeliveryTopic.Truncating(topic);

        delivery.Value.Length.ShouldBeLessThanOrEqualTo(256);
        delivery.Value.ShouldEndWith("…");
        HasLoneSurrogate(delivery.Value).ShouldBeFalse();
    }

    [Fact]
    public void A_nul_in_a_reason_is_written_as_an_escape()
    {
        var reason = RejectionReason.Truncating("a\0b");

        reason.Value.ShouldBe("a\\u0000b");
    }

    [Theory]
    [InlineData(600, false)]
    [InlineData(511, true)]
    public void A_reason_longer_than_the_column_is_cut_to_fit_without_splitting_a_surrogate_pair(
        int prefixLength,
        bool pairAtTheCut)
    {
        var text = new string('x', prefixLength) + (pairAtTheCut ? "😀" : string.Empty) + new string('y', 100);

        var reason = RejectionReason.Truncating(text);

        reason.Value.Length.ShouldBeLessThanOrEqualTo(512);
        text.StartsWith(reason.Value, StringComparison.Ordinal).ShouldBeTrue();
        HasLoneSurrogate(reason.Value).ShouldBeFalse();
        reason.Value.Length.ShouldBe(pairAtTheCut ? 511 : 512);
    }

    private static bool HasLoneSurrogate(string value)
    {
        var unpaired = value.Count(char.IsSurrogate)
            - (2 * Enumerable.Range(0, Math.Max(0, value.Length - 1))
                .Count(index => char.IsHighSurrogate(value[index]) && char.IsLowSurrogate(value[index + 1])));

        return unpaired != 0;
    }
}
