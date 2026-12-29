namespace SmartSentinelEye.Shared.Kernel.Tests;

/// <summary>
/// The three guarded <see cref="Uri"/> reads (<see cref="UrlAuthority.TryReadHost"/>,
/// <see cref="UrlAuthority.TryReadUserInfo"/> and the parse inside <see cref="UrlRedaction.ToOrigin"/>) on the text
/// that made <see cref="Uri"/> throw <see cref="IndexOutOfRangeException"/> before .NET 11. Each row states what
/// the runtime does with it now.
/// </summary>
public class UrlAuthorityGuardedReadCharacterisationTests
{
    private const string ColonBeforeAPrefixLength = "rtsp://[1:2:3:4:5:6:7:8:/64]";

    private const string ColonBeforeAPrefixLengthAndAZone = "rtsp://[]@[1:2:3:4:5:6:7:8:/64%25eth0]/s";

    public static TheoryData<string> InvisibleFileAuthorities =>
    [
        "FILE://" + (char)0x200E + "/x",
        "file:/\\" + (char)0x200E,
    ];

    [Theory]
    [MemberData(nameof(InvisibleFileAuthorities))]
    public void An_invisible_file_authority_is_read_as_an_empty_host_without_throwing(string url)
    {
        UrlAuthority.TryReadHost(url, out var host).ShouldBeTrue();
        host.ShouldBe(string.Empty);
        UrlAuthority.TryReadUserInfo(url, out var userInfo).ShouldBeTrue();
        userInfo.ShouldBe(string.Empty);
    }

    [Theory]
    [MemberData(nameof(InvisibleFileAuthorities))]
    public void ToOrigin_answers_the_placeholder_for_an_invisible_file_authority(string url)
    {
        UrlRedaction.ToOrigin(url).ShouldBe(UrlRedaction.Unparseable);
    }

    [Theory]
    [InlineData(ColonBeforeAPrefixLength)]
    [InlineData(ColonBeforeAPrefixLengthAndAZone)]
    public void A_colon_before_a_prefix_length_is_refused_by_the_parser_and_every_read(string url)
    {
        Uri.TryCreate(url, UriKind.Absolute, out _).ShouldBeFalse();
        UrlAuthority.TryReadHost(url, out var host).ShouldBeFalse();
        host.ShouldBeNull();
        UrlAuthority.TryReadUserInfo(url, out var userInfo).ShouldBeFalse();
        userInfo.ShouldBeNull();
        UrlRedaction.ToOrigin(url).ShouldBe(UrlRedaction.Unparseable);
    }

    [Fact]
    public void Uri_TryCreate_refuses_text_that_is_not_a_url()
    {
        Uri.TryCreate("not a url", UriKind.Absolute, out _).ShouldBeFalse();
    }

    [Fact]
    public void Every_read_answers_false_or_the_placeholder_for_text_that_is_not_a_url()
    {
        UrlAuthority.TryReadHost("not a url", out var host).ShouldBeFalse();
        host.ShouldBeNull();
        UrlAuthority.TryReadUserInfo("not a url", out var userInfo).ShouldBeFalse();
        userInfo.ShouldBeNull();
        UrlRedaction.ToOrigin("not a url").ShouldBe(UrlRedaction.Unparseable);
    }

    [Fact]
    public void TryReadHost_reads_the_host_of_an_ordinary_address()
    {
        UrlAuthority.TryReadHost("rtsp://cam/s", out var host).ShouldBeTrue();
        host.ShouldBe("cam");
    }

    [Fact]
    public void TryReadUserInfo_reads_the_user_info_of_an_ordinary_address()
    {
        UrlAuthority.TryReadUserInfo("rtsp://u%40x@cam/s", out var userInfo).ShouldBeTrue();
        userInfo.ShouldBe("u%40x");
    }

    [Fact]
    public void ToOrigin_renders_scheme_host_and_a_non_default_port()
    {
        UrlRedaction.ToOrigin("rtsp://cam:554/x").ShouldBe("rtsp://cam:554");
    }
}
