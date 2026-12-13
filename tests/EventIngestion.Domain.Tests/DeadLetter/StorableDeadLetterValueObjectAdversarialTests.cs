using System.Text;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;

namespace SmartSentinelEye.EventIngestion.Domain.Tests.DeadLetter;

public class StorableDeadLetterValueObjectAdversarialTests
{
    private const string Pair = "😀";

    // Each row defeats one plausible rewrite of "valid UTF-8, no NUL, does not begin with the marker".
    [Theory]
    [InlineData("{\"note\":\"base64:abc\"}", "the marker anywhere but the start")]
    [InlineData("base64", "the marker without its colon")]
    [InlineData("Base64:abc", "the marker in another case")]
    [InlineData(" base64:abc", "the marker after a space")]
    [InlineData("﻿base64:abc", "the marker after a BOM, which a culture-sensitive StartsWith ignores")]
    [InlineData("﻿{}", "a BOM")]
    [InlineData("a�b", "a literal replacement character")]
    [InlineData("4-byte 😀 text", "a 4-byte sequence")]
    [InlineData("\u0001\u001F\u007F", "control characters other than NUL")]
    public void A_utf8_body_without_nul_that_does_not_begin_with_the_exact_marker_is_kept_byte_for_byte(
        string text,
        string because)
    {
        var body = Encoding.UTF8.GetBytes(text);

        var payload = RawPayload.FromBody(body);

        payload.Value.ShouldBe(text, because);
        Encoding.UTF8.GetBytes(payload.Value).ShouldBe(body, because);
    }

    [Theory]
    [InlineData("00", "base64:AA==", "a NUL as the first and only byte")]
    [InlineData("6261736536343A", "base64:YmFzZTY0Og==", "exactly the marker and nothing after it")]
    [InlineData("FBFF00", "base64:+/8A", "the standard alphabet, not the URL-safe one")]
    [InlineData("F09F98", "base64:8J+Y", "a 4-byte sequence cut short")]
    [InlineData("EDA080", "base64:7aCA", "an encoded surrogate")]
    [InlineData("C080", "base64:wIA=", "an overlong NUL")]
    public void A_body_that_is_not_storable_text_is_encoded_whole_and_decodes_back_to_its_bytes(
        string hex,
        string expected,
        string because)
    {
        var body = Convert.FromHexString(hex);

        var payload = RawPayload.FromBody(body);

        payload.Value.ShouldBe(expected, because);
        Convert.FromBase64String(payload.Value["base64:".Length..]).ShouldBe(body, because);
    }

    [Fact]
    public void A_text_body_spelling_out_another_bodys_stored_form_is_stored_differently()
    {
        var binary = RawPayload.FromBody([0x00]);

        var spelledOut = RawPayload.FromBody(Encoding.UTF8.GetBytes(binary.Value));

        spelledOut.Value.ShouldBe("base64:YmFzZTY0OkFBPT0=");
        spelledOut.Value.ShouldNotBe(binary.Value);
    }

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(4096)]
    public void A_topic_is_cut_only_once_it_exceeds_the_column_and_then_to_exactly_the_column_width(int length)
    {
        var topic = "fab/hamburg/plc/" + new string('d', length - 16);

        var delivery = DeliveryTopic.Truncating(topic);

        delivery.Value.ShouldBe(length <= 256 ? topic : topic[..255] + "…");
    }

    [Theory]
    [InlineData(253, 255, "the pair ends inside what is kept, so backing off would orphan its high half")]
    [InlineData(255, 255, "the pair starts right after the cut, so nothing kept needs to go")]
    public void A_surrogate_pair_near_the_topic_cut_is_kept_or_dropped_whole_and_nothing_else_is_lost(
        int pairAt,
        int kept,
        string because)
    {
        var topic = new string('a', pairAt) + Pair + new string('b', 300);

        var delivery = DeliveryTopic.Truncating(topic);

        delivery.Value.ShouldBe(topic[..kept] + "…", because);
    }

    [Theory]
    [InlineData("fab/", 254)]
    [InlineData("fab/x", 255)]
    public void A_topic_made_of_surrogate_pairs_is_cut_on_a_pair_boundary_whichever_way_the_pairs_fall(
        string prefix,
        int kept)
    {
        var topic = prefix + string.Concat(Enumerable.Repeat(Pair, 200));

        var delivery = DeliveryTopic.Truncating(topic);

        delivery.Value.ShouldBe(topic[..kept] + "…");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_topic_is_refused_rather_than_stored_as_an_address(string? value) =>
        Should.Throw<ArgumentException>(() => DeliveryTopic.Truncating(value!));

    [Theory]
    [InlineData("\0abc", "\\u0000abc")]
    [InlineData("abc\0", "abc\\u0000")]
    [InlineData("\0", "\\u0000")]
    [InlineData("a\0\0b", "a\\u0000\\u0000b")]
    public void Every_nul_in_a_reason_is_escaped_wherever_it_stands(string value, string expected) =>
        RejectionReason.Truncating(value).Value.ShouldBe(expected);

    // A JSON or regex escaper also turns D9's NUL into \u0000, and mangles everything below on the way.
    [Theory]
    [InlineData("'nope}' is an invalid JSON literal. Path: $.a")]
    [InlineData("quote \" backslash \\ the text \\u0000 already escaped")]
    [InlineData("<&> é ✓ 😀")]
    [InlineData("tab\tnewline\nreturn\r")]
    public void A_reason_without_a_nul_is_kept_character_for_character(string value) =>
        RejectionReason.Truncating(value).Value.ShouldBe(value);

    [Theory]
    [InlineData(510, 1)]
    [InlineData(400, 30)]
    [InlineData(0, 100)]
    public void A_reason_that_outgrows_the_column_only_once_its_nuls_are_escaped_is_cut_after_escaping(
        int prefix,
        int nuls)
    {
        var escaped = new string('x', prefix) + string.Concat(Enumerable.Repeat("\\u0000", nuls));

        var reason = RejectionReason.Truncating(new string('x', prefix) + new string('\0', nuls));

        reason.Value.ShouldBe(escaped[..Math.Min(512, escaped.Length)]);
    }

    [Theory]
    [InlineData(512)]
    [InlineData(513)]
    public void A_reason_is_cut_only_once_it_exceeds_the_column(int length)
    {
        var text = new string('x', length);

        var reason = RejectionReason.Truncating(text);

        reason.Value.ShouldBe(text[..512]);
    }

    [Theory]
    [InlineData(510, 512, "the pair ends inside what is kept, so backing off would orphan its high half")]
    [InlineData(512, 512, "the pair starts right after the cut, so nothing kept needs to go")]
    public void A_surrogate_pair_near_the_reason_cut_is_kept_or_dropped_whole_and_nothing_else_is_lost(
        int pairAt,
        int kept,
        string because)
    {
        var text = new string('x', pairAt) + Pair + new string('y', 100);

        var reason = RejectionReason.Truncating(text);

        reason.Value.ShouldBe(text[..kept], because);
    }

    [Theory]
    [InlineData("", 512)]
    [InlineData("x", 511)]
    public void A_reason_made_of_surrogate_pairs_is_cut_on_a_pair_boundary_whichever_way_the_pairs_fall(
        string prefix,
        int kept)
    {
        var text = prefix + string.Concat(Enumerable.Repeat(Pair, 300));

        var reason = RejectionReason.Truncating(text);

        reason.Value.ShouldBe(text[..kept]);
    }

    // The pair sits at 506-507 before escaping and at 511-512 after, so only a cut that looks at the escaped text sees it.
    [Fact]
    public void A_pair_that_only_reaches_the_reason_cut_once_a_nul_before_it_is_escaped_is_not_split()
    {
        var text = "\0" + new string('x', 505) + Pair + new string('y', 100);

        var reason = RejectionReason.Truncating(text);

        reason.Value.ShouldBe("\\u0000" + new string('x', 505));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_reason_is_refused_rather_than_stored_as_an_explanation(string? value) =>
        Should.Throw<ArgumentException>(() => RejectionReason.Truncating(value!));
}
