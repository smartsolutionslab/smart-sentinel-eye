using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.StreamDistribution.Application.Commands.Handlers;
using SmartSentinelEye.StreamDistribution.Application.EventHandlers;
using SmartSentinelEye.StreamDistribution.Application.Tests.Fakes;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.Tests.EventHandlers;

/// <summary>
/// ADR-0208: the camera events have one queue each, so a retirement or an address change can be handled before the
/// registration. The registration must then not undo it.
/// </summary>
public class CameraEventBeforeRegistrationTests
{
    private const string RegisteredUrl = "rtsp://10.0.5.1/h264";
    private const string ChangedUrl = "rtsp://10.0.5.2/h264";
    private const string NewestUrl = "rtsp://10.0.5.3/h264";

    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-12-27T10:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_camera_retired_before_its_registration_arrives_never_gets_a_live_stream()
    {
        Harness harness = new();

        await harness.RetireAsync(RegisteredUrl);

        harness.Stream.State.ShouldBe(StreamState.Retired);

        await harness.RegisterAsync();

        harness.Stream.State.ShouldBe(StreamState.Retired);
        harness.Gateway.AddCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_retirement_that_arrives_first_records_the_cameras_fab_address_and_operator()
    {
        Harness harness = new();

        await harness.RetireAsync(RegisteredUrl);

        harness.Stream.Camera.Value.ShouldBe(harness.Camera);
        harness.Stream.Fab.Value.ShouldBe("dresden");
        harness.Stream.SourceUrl.Value.ShouldBe(RegisteredUrl);
        harness.Stream.Provisioning.By.Value.ShouldBe(harness.Retirer);
    }

    [Fact]
    public async Task The_stream_of_an_early_retirement_is_already_retired_when_it_is_first_saved()
    {
        Harness harness = new();
        await harness.RetireAsync(RegisteredUrl);

        harness.Streams.SaveCallCount.ShouldBe(1);
        harness.Stream.State.ShouldBe(StreamState.Retired);
    }

    [Fact]
    public async Task A_camera_re_addressed_before_its_registration_arrives_streams_from_the_new_address()
    {
        Harness harness = new();

        await harness.ChangeAddressAsync(ChangedUrl, previousVersion: 0);

        harness.Stream.SourceUrl.Value.ShouldBe(ChangedUrl);
        harness.Stream.State.ShouldBe(StreamState.Provisioning);
        harness.Stream.Fab.Value.ShouldBe("dresden");
        harness.Stream.Provisioning.By.Value.ShouldBe(harness.Changer);

        await harness.RegisterAsync();

        harness.Stream.SourceUrl.Value.ShouldBe(ChangedUrl);
        harness.Gateway.AddCalls.ShouldBe([(harness.Stream.Path, ChangedUrl)]);
    }

    [Fact]
    public async Task An_address_change_that_arrives_first_leaves_the_media_path_to_the_sweep()
    {
        Harness harness = new();

        await harness.ChangeAddressAsync(ChangedUrl, previousVersion: 0);

        harness.Stream.SourceUrl.Value.ShouldBe(ChangedUrl);
        harness.Gateway.AddCalls.ShouldBeEmpty();
        harness.Gateway.RepointCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_camera_re_addressed_then_retired_before_its_registration_stays_retired()
    {
        Harness harness = new();

        await harness.ChangeAddressAsync(ChangedUrl, previousVersion: 0);
        await harness.RetireAsync(ChangedUrl);
        await harness.RegisterAsync();

        harness.Stream.State.ShouldBe(StreamState.Retired);
        harness.Gateway.AddCalls.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_address_change_that_arrives_after_an_early_retirement_does_not_revive_the_camera()
    {
        Harness harness = new();

        await harness.RetireAsync(ChangedUrl);
        await harness.ChangeAddressAsync(ChangedUrl, previousVersion: 0);
        await harness.RegisterAsync();

        harness.Stream.State.ShouldBe(StreamState.Retired);
        harness.Gateway.AddCalls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(null, null)]
    public async Task Of_two_early_address_changes_the_newer_one_wins_whichever_arrives_first(int? newer, int? older)
    {
        Harness harness = new();

        await harness.ChangeAddressAsync(NewestUrl, newer, Moment.AddMinutes(2));
        await harness.ChangeAddressAsync(ChangedUrl, older, Moment.AddMinutes(1));
        await harness.RegisterAsync();

        harness.Stream.SourceUrl.Value.ShouldBe(NewestUrl);
        harness.Gateway.AddCalls.ShouldBe([(harness.Stream.Path, NewestUrl)]);
    }

    [Theory]
    [InlineData(null, LogLevel.Information)]
    [InlineData("rtsp://user@cam/SECRET", LogLevel.Warning)]
    public async Task An_early_retirement_without_a_usable_address_is_acknowledged_and_logged(
        string? url,
        LogLevel level)
    {
        Harness harness = new();

        await harness.RetireAsync(url);

        harness.Streams.Streams.ShouldBeEmpty();
        harness.Streams.SaveCallCount.ShouldBe(0);
        harness.Gateway.RemoveCalls.ShouldBeEmpty();
        var entry = harness.RetireLogger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(level);
        entry.Message.ShouldNotContain("SECRET");
    }

    private sealed class Harness
    {
        private readonly CameraRegisteredIntegrationEventHandler registration;
        private readonly CameraAddressChangedIntegrationEventHandler addressChange;
        private readonly CameraRetiredIntegrationEventHandler retirement;

        public Harness()
        {
            FixedClock clock = new(Moment);

            registration = new(
                new ProvisionStreamCommandHandler(
                    Streams,
                    Gateway,
                    clock,
                    NullLogger<ProvisionStreamCommandHandler>.Instance),
                NullLogger<CameraRegisteredIntegrationEventHandler>.Instance);
            addressChange = new(
                new RepointStreamCommandHandler(
                    Streams,
                    Gateway,
                    clock,
                    NullLogger<RepointStreamCommandHandler>.Instance),
                NullLogger<CameraAddressChangedIntegrationEventHandler>.Instance);
            retirement = new(
                new RetireStreamCommandHandler(Streams, Gateway, clock, RetireLogger),
                NullLogger<CameraRetiredIntegrationEventHandler>.Instance);
        }

        public Guid Camera { get; } = Guid.CreateVersion7();

        public Guid Changer { get; } = Guid.CreateVersion7();

        public Guid Retirer { get; } = Guid.CreateVersion7();

        public InMemoryStreamRepository Streams { get; } = new();

        public FakeRtspGateway Gateway { get; } = new();

        public CapturingLogger<RetireStreamCommandHandler> RetireLogger { get; } = new();

        public Domain.Stream.Stream Stream => Streams.Streams.ShouldHaveSingleItem();

        public Task RegisterAsync() =>
            registration.Handle(new CameraRegisteredV1(
                Camera, "Line-1", RegisteredUrl, Moment, Guid.CreateVersion7(), Metadata()));

        public Task ChangeAddressAsync(string url, int? previousVersion, DateTimeOffset? changedAt = null) =>
            addressChange.Handle(new CameraAddressChangedV1(
                Camera,
                "dresden",
                RegisteredUrl,
                url,
                changedAt ?? Moment.AddMinutes(1),
                Changer,
                Metadata(),
                previousVersion));

        public Task RetireAsync(string? url) =>
            retirement.Handle(new CameraRetiredV1(
                Camera, "dresden", "Line-1", Moment.AddMinutes(3), Retirer, Metadata(), url));

        private static EventMetadata Metadata() => new(Guid.CreateVersion7(), Moment, "dresden", null);
    }
}
