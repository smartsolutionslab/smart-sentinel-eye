using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Application.Commands;

/// <summary>
/// Corrects a camera's name and RTSP address as one edit: both are applied under one
/// <paramref name="ExpectedVersion"/>, or neither is (ADR-0178).
/// </summary>
public sealed record ChangeCameraConfigurationCommand(
    FabIdentifier Fab,
    CameraIdentifier Camera,
    CameraName Name,
    RtspUrl Url,
    int ExpectedVersion,
    OperatorIdentifier ChangedBy)
    : ICommand<Result<CameraIdentifier, ChangeCameraConfigurationError>>;
