using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.StreamDistribution.Application.Commands.Handlers;
using SmartSentinelEye.StreamDistribution.Application.EventHandlers;
using SmartSentinelEye.StreamDistribution.Application.Tests.Fakes;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.Tests.EventHandlers;

/// <summary>
/// Characterisation: a registration redelivered after a later address change or retire follows the row, not the
/// stale message.
/// </summary>
public class CameraRegistrationRedeliveryCharacterisationTests
{
    private const string RegisteredUrl = "rtsp://10.0.5.1/h264";
    private const string ChangedUrl = "rtsp://10.0.5.2/h264";

    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-12-17T10:00:00Z", CultureInfo.InvariantCulture);

    private static readonly EventMetadata Metadata = new(
        Guid.Parse("00000000-0000-0000-0000-0000000000aa", CultureInfo.InvariantCulture),
        Moment,
        "munich",
        null);

    [Fact]
    public async Task A_registration_redelivered_after_an_address_change_adds_the_path_at_the_changed_address()
    {
        var harness = new Harness();
        var registered = harness.Registered(RegisteredUrl);
        harness.Gateway.OnAddPath = (_, _) => throw new HttpRequestException("MediaMTX down");
        harness.Gateway.OnRepointPath = (_, _) => throw new HttpRequestException("MediaMTX down");

        await Should.ThrowAsync<InvalidOperationException>(() => harness.Registration.Handle(registered));

        var stream = harness.Streams.Streams.ShouldHaveSingleItem();
        stream.State.ShouldBe(StreamState.Provisioning);
        stream.SourceUrl.Value.ShouldBe(RegisteredUrl);

        List<string> urlsAsCommitted = [];
        harness.Streams.OnSave = () => urlsAsCommitted.Add(stream.SourceUrl.Value);

        await Should.ThrowAsync<InvalidOperationException>(
            () => harness.AddressChange.Handle(harness.AddressChanged(ChangedUrl)));

        urlsAsCommitted.ShouldBe([ChangedUrl]);
        stream.SourceUrl.Value.ShouldBe(ChangedUrl);

        harness.Gateway.OnAddPath = (_, _) => { };
        var addsBefore = harness.Gateway.AddCalls.Count;

        await harness.Registration.Handle(registered);

        var adds = harness.Gateway.AddCalls.Skip(addsBefore).ToList();
        var add = adds.ShouldHaveSingleItem();
        add.Path.ShouldBe(stream.Path);
        add.Source.ShouldBe(ChangedUrl);
    }

    [Fact]
    public async Task A_registration_redelivered_after_the_camera_was_retired_adds_no_path()
    {
        var harness = new Harness();
        var registered = harness.Registered(RegisteredUrl);
        harness.Gateway.OnAddPath = (_, _) => throw new HttpRequestException("MediaMTX down");

        await Should.ThrowAsync<InvalidOperationException>(() => harness.Registration.Handle(registered));

        await harness.Retirement.Handle(harness.Retired());

        var stream = harness.Streams.Streams.ShouldHaveSingleItem();
        stream.State.ShouldBe(StreamState.Retired);

        harness.Gateway.OnAddPath = (_, _) => { };
        var removesBefore = harness.Gateway.RemoveCalls.Count;

        await harness.Registration.Handle(registered);

        harness.Gateway.AddCalls.ShouldBeEmpty();
        harness.Streams.Streams.ShouldHaveSingleItem().State.ShouldBe(StreamState.Retired);
        harness.Gateway.RemoveCalls.Skip(removesBefore).ShouldBe([stream.Path]);
    }

    private sealed class Harness
    {
        private readonly Guid camera = Guid.CreateVersion7();
        private readonly Guid actor = Guid.CreateVersion7();

        public Harness()
        {
            FixedClock clock = new(Moment);

            Registration = new CameraRegisteredIntegrationEventHandler(
                new ProvisionStreamCommandHandler(
                    Streams,
                    Gateway,
                    clock,
                    NullLogger<ProvisionStreamCommandHandler>.Instance),
                NullLogger<CameraRegisteredIntegrationEventHandler>.Instance);
            AddressChange = new CameraAddressChangedIntegrationEventHandler(
                new RepointStreamCommandHandler(
                    Streams,
                    Gateway,
                    clock,
                    NullLogger<RepointStreamCommandHandler>.Instance),
                NullLogger<CameraAddressChangedIntegrationEventHandler>.Instance);
            Retirement = new CameraRetiredIntegrationEventHandler(
                new RetireStreamCommandHandler(
                    Streams,
                    Gateway,
                    clock,
                    NullLogger<RetireStreamCommandHandler>.Instance),
                NullLogger<CameraRetiredIntegrationEventHandler>.Instance);
        }

        public InMemoryStreamRepository Streams { get; } = new();

        public FakeRtspGateway Gateway { get; } = new();

        public CameraRegisteredIntegrationEventHandler Registration { get; }

        public CameraAddressChangedIntegrationEventHandler AddressChange { get; }

        public CameraRetiredIntegrationEventHandler Retirement { get; }

        public CameraRegisteredV1 Registered(string url) =>
            new(camera, "Line-1", url, Moment, actor, Metadata);

        public CameraAddressChangedV1 AddressChanged(string url) =>
            new(
                Camera: camera,
                Fab: "munich",
                PreviousUrl: RegisteredUrl,
                Url: url,
                ChangedAt: Moment.AddMinutes(1),
                ChangedBy: actor,
                Metadata: Metadata);

        public CameraRetiredV1 Retired() =>
            new(
                Camera: camera,
                Fab: "munich",
                Name: "Line-1",
                RetiredAt: Moment.AddMinutes(2),
                RetiredBy: actor,
                Metadata: Metadata);
    }
}
