using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Domain.Tests.Stream;

/// <summary>
/// Addresses <see cref="Uri"/> accepted until .NET 11 and refuses since: a prefix length inside the brackets, and
/// a zone holding punctuation other than '.', '-', '_' and '~'. New writes are refused, stored rows stay readable.
/// </summary>
public class StreamSourceUrlRuntimeParserRefusalTests
{
    private const string UnreadableHostRefusal =
        "value: must name a host the parser can read: the address inside the brackets is malformed, for example a ':' left before a '/' prefix length (Parameter 'value')";

    public static TheoryData<string> Addresses =>
    [
        "rtsp://[fe80::1/64]/x",
        "rtsp://[fe80::1/64%25eth0]/s",
        "rtsp://[fe80::1%25eth0/64]/s",
        "rtsp://[fe80::1%25eth0/64]:8554/x",
        "rtsp://[1:2:3:4:5:6:7::/64]/s",
        "rtsp://[1:2:3:4:5:6:7:8/64]/s",
        "rtsp://[fe80::1%25eth0:1]/s",
        "rtsp://[fe80::1%25eth0!$&'()*+,;=]/s",
    ];

    [Theory]
    [MemberData(nameof(Addresses))]
    public void From_refuses_an_address_the_runtime_parser_no_longer_reads(string address)
    {
        var refused = Should.Throw<ArgumentException>(() => StreamSourceUrl.From(address));

        refused.Message.ShouldBe(UnreadableHostRefusal);
    }

    [Theory]
    [MemberData(nameof(Addresses))]
    public void FromStored_still_reads_such_an_address_back(string address)
    {
        StreamSourceUrl.FromStored(address).Value.ShouldBe(address);
    }

    [Theory]
    [MemberData(nameof(Addresses))]
    public void The_origin_of_such_an_address_is_withheld(string address)
    {
        UrlRedaction.ToOrigin(address).ShouldBe(UrlRedaction.Unparseable);
    }
}
