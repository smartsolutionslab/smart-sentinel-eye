using System.Text;
using System.Text.Json;
using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.EventIngestion.Domain.Tests.Event;

public class PayloadTests
{
    [Fact]
    public void From_string_round_trips_a_simple_object()
    {
        var payload = Payload.From("{\"cycleId\":\"abc\"}");
        payload.Value.ShouldBe("{\"cycleId\":\"abc\"}");
    }

    [Fact]
    public void From_string_canonicalises_redundant_whitespace()
    {
        var payload = Payload.From("{  \"a\" :  1   }");
        payload.Value.ShouldBe("{\"a\":1}");
    }

    [Fact]
    public void From_string_rejects_non_JSON()
    {
        Action act = () => Payload.From("not-json");
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void From_string_rejects_payload_above_64_KB()
    {
        var overlong = "{\"data\":\"" + new string('a', Payload.MaximumBytes) + "\"}";
        Encoding.UTF8.GetByteCount(overlong).ShouldBeGreaterThan(Payload.MaximumBytes);
        Action act = () => Payload.From(overlong);
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void From_document_round_trips()
    {
        using var doc = JsonDocument.Parse("{\"a\":1,\"b\":[true,false]}");
        Payload.From(doc).Value.ShouldBe("{\"a\":1,\"b\":[true,false]}");
    }

    [Fact]
    public void From_document_rejects_above_limit()
    {
        var overlong = "{\"data\":\"" + new string('a', Payload.MaximumBytes) + "\"}";
        using var doc = JsonDocument.Parse(overlong);
        Action act = () => Payload.From(doc);
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void From_element_rejects_an_undefined_element()
    {
        JsonElement undefined = default;
        undefined.ValueKind.ShouldBe(JsonValueKind.Undefined);

        Action act = () => Payload.From(undefined);

        act.ShouldThrow<ArgumentException>().Message.ShouldContain("missing", Case.Insensitive);
    }

    [Fact]
    public void From_element_accepts_a_json_null_element()
    {
        using var doc = JsonDocument.Parse("null");
        Payload.From(doc.RootElement).Value.ShouldBe("null");
    }

    [Fact]
    public void From_element_accepts_a_scalar_element()
    {
        using var doc = JsonDocument.Parse("\"oops\"");
        Payload.From(doc.RootElement).Value.ShouldBe("\"oops\"");
    }

    [Fact]
    public void From_element_round_trips_an_object()
    {
        using var doc = JsonDocument.Parse("{\"cycleId\":\"abc\"}");
        Payload.From(doc.RootElement).Value.ShouldBe("{\"cycleId\":\"abc\"}");
    }

    [Theory]
    [InlineData("""{"text":"a\u0000b"}""")]
    [InlineData("""{"a\u0000b":1}""")]
    [InlineData("""["ok",{"deep":["\u0000"]}]""")]
    [InlineData("""{"text":"a\ud800b"}""")]
    [InlineData("""{"v":1e309}""")]
    [InlineData("""{"v":-1E+200000}""")]
    [InlineData("""{"v":1e-1075}""")]
    [InlineData("""{"v":1e99999999999}""")]
    public void From_string_rejects_what_the_event_store_cannot_hold(string json)
    {
        Should.Throw<ArgumentException>(() => Payload.From(json));
    }

    [Theory]
    [InlineData("""{"text":"a\\u0000b"}""")]
    [InlineData("""{"text":"\ud83d\ude00"}""")]
    [InlineData("""{"v":[0,-12.5,1.7e308,5e-324]}""")]
    public void From_string_accepts_what_the_event_store_can_hold(string json)
    {
        Should.NotThrow(() => Payload.From(json));
    }

    [Theory]
    [InlineData("1e308", 423)]
    [InlineData("1e308", 10_000)]
    [InlineData("1e-1074", 8_000)]
    [InlineData("-1.5E+300", 5_000)]
    public void From_string_rejects_a_payload_whose_numbers_grow_too_large_when_written_out(string number, int count)
    {
        var payload = ArrayOf(number, count);
        Encoding.UTF8.GetByteCount(payload).ShouldBeLessThanOrEqualTo(Payload.MaximumBytes);

        Should.Throw<ArgumentException>(() => Payload.From(payload));
    }

    [Theory]
    [InlineData("1", 32_000)]
    [InlineData("1e308", 422)]
    [InlineData("1.5e-7", 9_000)]
    [InlineData("-1.1754944e-38", 2_600)]
    public void From_string_accepts_a_payload_whose_numbers_grow_moderately_when_written_out(string number, int count)
    {
        var payload = ArrayOf(number, count);

        Payload.From(payload).Value.ShouldBe(payload);
    }

    private static string ArrayOf(string number, int count) =>
        $"[{string.Join(',', Enumerable.Repeat(number, count))}]";
}
