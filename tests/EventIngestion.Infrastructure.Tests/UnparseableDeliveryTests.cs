using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class UnparseableDeliveryTests
{
    [Fact]
    public void A_delivery_whose_topic_is_cut_before_its_device_segment_is_still_attributed_to_the_fab_its_full_topic_names()
    {
        var topic = "fab/hamburg/" + new string('s', 300) + "/dev-1";

        var delivery = MqttSubscriberHostedService.ToUnparseableDelivery(
            topic,
            "{not json"u8.ToArray(),
            "envelope parse failed: x");

        delivery.Topic.Value.Split('/').Length.ShouldBe(
            3,
            "the cut must remove a separator, or this test cannot tell the full topic from the cut one");
        delivery.Topic.Value.ShouldBe(topic[..255] + "…");
        delivery.Fab.ShouldBe(FabIdentifier.From("hamburg"));
    }

    [Fact]
    public void An_unparseable_delivery_carries_the_storable_forms_of_its_body_and_reason()
    {
        var topic = "fab/hamburg/plc/dev-1";
        byte[] body = [0x08, 0x00, 0x12, 0x05];

        var delivery = MqttSubscriberHostedService.ToUnparseableDelivery(
            topic,
            body,
            "envelope parse failed: a\0b");

        delivery.Topic.Value.ShouldBe(topic);
        delivery.Fab.ShouldBe(FabIdentifier.From("hamburg"));
        delivery.Payload.Value.ShouldBe("base64:CAASBQ==");
        delivery.Reason.Value.ShouldBe("envelope parse failed: a\\u0000b");
    }
}
