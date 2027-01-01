using System.Globalization;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.CameraCatalog.Application.Commands;
using SmartSentinelEye.CameraCatalog.Application.Commands.Handlers;
using SmartSentinelEye.CameraCatalog.Application.Tests.Fakes;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.CameraCatalog.Domain.Camera.Events;
using SmartSentinelEye.CameraCatalog.Domain.Tests.Camera.Builders;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Application.Tests.Commands;

public class ChangeCameraConfigurationCommandHandlerTests
{
    private static readonly DateTimeOffset FixedMoment =
        DateTimeOffset.Parse("2026-08-24T11:00:00Z", CultureInfo.InvariantCulture);

    private static readonly OperatorIdentifier AnAdmin = OperatorIdentifier.From(Guid.CreateVersion7());

    private readonly InMemoryCameraRepository cameras = new();
    private readonly CapturingLogger<ChangeCameraConfigurationCommandHandler> logger = new();

    [Fact]
    public async Task Both_fields_are_stored_by_one_save_that_announces_each_once()
    {
        var camera = Seed("munich", "line-3-inlet");
        var savesBefore = cameras.SaveCallCount;

        var result = await HandleAsync(CommandFor(camera));

        result.IsSuccess.ShouldBeTrue();
        camera.Name.Value.ShouldBe("line-4-inlet");
        camera.Url.Value.ShouldBe("rtsp://10.0.9.9/h264");
        camera.PendingEvents.OfType<CameraRenamedDomainEvent>().ShouldHaveSingleItem();
        camera.PendingEvents.OfType<CameraAddressChangedDomainEvent>().ShouldHaveSingleItem()
            .PreviousVersion.Value.ShouldBe(camera.Version);
        cameras.SaveCallCount.ShouldBe(savesBefore + 1);
    }

    [Fact]
    public async Task A_field_already_at_its_value_announces_only_the_other()
    {
        var camera = Seed("munich", "line-4-inlet");

        var result = await HandleAsync(CommandFor(camera));

        result.IsSuccess.ShouldBeTrue();
        camera.PendingEvents.ShouldHaveSingleItem().ShouldBeOfType<CameraAddressChangedDomainEvent>();
    }

    [Fact]
    public async Task A_case_only_name_change_is_not_taken_by_the_camera_itself()
    {
        var camera = Seed("munich", "Line-4-Inlet");

        var result = await HandleAsync(CommandFor(camera));

        result.IsSuccess.ShouldBeTrue();
        camera.Name.Value.ShouldBe("line-4-inlet");
    }

    [Fact]
    public async Task Another_fabs_camera_is_not_found()
    {
        var camera = Seed("dresden", "line-3-inlet");

        var result = await HandleAsync(CommandFor(camera) with { Fab = FabIdentifier.From("munich") });

        result.Error.ShouldBeOfType<ChangeCameraConfigurationError.CameraNotFound>();
        ShouldBeUnchanged(camera, "line-3-inlet");
    }

    [Fact]
    public async Task A_stale_version_applies_neither_field()
    {
        var camera = Seed("munich", "line-3-inlet");

        var result = await HandleAsync(CommandFor(camera) with { ExpectedVersion = camera.Version + 1 });

        result.Error.ShouldBeOfType<ChangeCameraConfigurationError.VersionStale>();
        ShouldBeUnchanged(camera, "line-3-inlet");
    }

    [Fact]
    public async Task A_taken_name_applies_neither_field()
    {
        Seed("munich", "line-4-inlet");
        var camera = Seed("munich", "line-3-inlet");

        var result = await HandleAsync(CommandFor(camera));

        result.Error.ShouldBeOfType<ChangeCameraConfigurationError.NameTaken>();
        ShouldBeUnchanged(camera, "line-3-inlet");
    }

    [Fact]
    public async Task A_retired_camera_takes_neither_field()
    {
        var camera = Seed("munich", "line-3-inlet");
        camera.Retire(AnAdmin, new FixedClock(FixedMoment));

        var result = await HandleAsync(CommandFor(camera));

        result.Error.ShouldBeOfType<ChangeCameraConfigurationError.CameraRetired>();
        ShouldBeUnchanged(camera, "line-3-inlet");
    }

    [Fact]
    public async Task The_log_carries_the_address_origin_and_never_its_path_or_query()
    {
        var camera = Seed("munich", "line-3-inlet");
        var command = CommandFor(camera) with { Url = RtspUrl.From("rtsp://10.0.9.9:8554/h264?token=secret") };

        await HandleAsync(command);

        var message = logger.Entries.ShouldHaveSingleItem();
        message.Level.ShouldBe(LogLevel.Information);
        message.Message.ShouldContain("rtsp://10.0.9.9:8554");
        message.Message.ShouldNotContain("secret");
        message.Message.ShouldNotContain("h264");
    }

    private static void ShouldBeUnchanged(Camera camera, string name)
    {
        camera.Name.Value.ShouldBe(name);
        camera.Url.Value.ShouldBe("rtsp://10.0.7.12/h264");
        camera.PendingEvents.OfType<CameraRenamedDomainEvent>().ShouldBeEmpty();
        camera.PendingEvents.OfType<CameraAddressChangedDomainEvent>().ShouldBeEmpty();
    }

    private Task<Result<CameraIdentifier, ChangeCameraConfigurationError>> HandleAsync(
        ChangeCameraConfigurationCommand command) =>
        new ChangeCameraConfigurationCommandHandler(cameras, new FixedClock(FixedMoment), logger)
            .HandleAsync(command, CancellationToken.None);

    private static ChangeCameraConfigurationCommand CommandFor(Camera camera) =>
        new(
            camera.Fab,
            camera.Id,
            CameraName.From("line-4-inlet"),
            RtspUrl.From("rtsp://10.0.9.9/h264"),
            camera.Version,
            AnAdmin);

    private Camera Seed(string fab, string name)
    {
        var camera = new CameraBuilder()
            .WithFab(fab)
            .WithName(name)
            .WithUrl("rtsp://10.0.7.12/h264")
            .RegisteredBy(AnAdmin)
            .At(FixedMoment)
            .Build();

        cameras.Add(camera);
        cameras.SaveAsync(CancellationToken.None).GetAwaiter().GetResult();
        camera.ClearPendingEvents();

        return camera;
    }
}
