using System.Net;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Application.Commands;

/// <summary>
/// Sealed-record failure hierarchy for <see cref="ChangeCameraConfigurationCommand"/>
/// (ADR-0047 + ADR-0089). Codes and statuses match the single-field edits (ADR-0119).
/// </summary>
public abstract record ChangeCameraConfigurationError(string Code, string Message, HttpStatusCode Status)
    : ApiError(Code, Message, Status)
{
    /// <summary>Also what another fab's camera resolves to, so it cannot be enumerated.</summary>
    public sealed record CameraNotFound(Guid Camera)
        : ChangeCameraConfigurationError(
            "CAMERA_NOT_FOUND",
            $"No camera with identifier '{Camera}' exists.",
            HttpStatusCode.NotFound);

    public sealed record CameraRetired(Guid Camera)
        : ChangeCameraConfigurationError(
            "CAMERA_RETIRED",
            $"Camera '{Camera}' is retired; it cannot be edited.",
            HttpStatusCode.Conflict);

    public sealed record NameTaken(string Name, string Fab)
        : ChangeCameraConfigurationError(
            "CAMERA_NAME_TAKEN",
            $"Another camera in fab '{Fab}' is already called '{Name}'. Names are unique per fab, ignoring case.",
            HttpStatusCode.Conflict);

    public sealed record VersionStale(Guid Camera, int Expected, int Actual)
        : ChangeCameraConfigurationError(
            "CAMERA_VERSION_STALE",
            $"Camera '{Camera}' is at version {Actual}, not {Expected}. Re-read it before reapplying your change.",
            HttpStatusCode.PreconditionFailed);
}

/// <summary>Builds the errors as the base type, which is what a handler's Result takes.</summary>
public static class ChangeCameraConfigurationFailures
{
    public static ChangeCameraConfigurationError CameraNotFound(Guid camera) =>
        new ChangeCameraConfigurationError.CameraNotFound(camera);

    public static ChangeCameraConfigurationError CameraRetired(Guid camera) =>
        new ChangeCameraConfigurationError.CameraRetired(camera);

    public static ChangeCameraConfigurationError NameTaken(string name, string fab) =>
        new ChangeCameraConfigurationError.NameTaken(name, fab);

    public static ChangeCameraConfigurationError VersionStale(Guid camera, int expected, int actual) =>
        new ChangeCameraConfigurationError.VersionStale(camera, expected, actual);
}
