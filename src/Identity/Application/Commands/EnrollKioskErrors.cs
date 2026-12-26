using System.Net;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Commands;

public abstract record EnrollKioskError(string Code, string Message, HttpStatusCode Status)
    : ApiError(Code, Message, Status)
{
    public sealed record KioskAlreadyEnrolled(string ClientId)
        : EnrollKioskError(
            "KIOSK_ALREADY_ENROLLED",
            $"A kiosk with clientId '{ClientId}' is already enrolled.",
            HttpStatusCode.Conflict);

    // 409, not 503: a retry cannot succeed until the deployment is reconfigured.
    public sealed record EnrolmentDisabled()
        : EnrollKioskError(
            "KIOSK_ENROLMENT_DISABLED",
            "Kiosk enrolment is not enabled in this deployment.",
            HttpStatusCode.Conflict);

    public sealed record InvalidName(string Reason)
        : EnrollKioskError(
            "KIOSK_INVALID_NAME",
            $"name rejected: {Reason}",
            HttpStatusCode.BadRequest);

    public sealed record KeycloakUnavailable(string Reason)
        : EnrollKioskError(
            "KEYCLOAK_UNAVAILABLE",
            KeycloakUnavailableText.Message,
            HttpStatusCode.BadGateway);
}

/// <summary>
/// Builds a <see cref="EnrollKioskError"/> as the base rather than the variant.
/// Generics are invariant, so an outcome inferred from a variant does not
/// convert to the Result a handler returns — failure call sites go through
/// here (ADR-0047).
/// </summary>
public static class EnrollKioskFailures
{
    public static EnrollKioskError KioskAlreadyEnrolled(string clientId) =>
        new EnrollKioskError.KioskAlreadyEnrolled(clientId);

    public static EnrollKioskError EnrolmentDisabled() =>
        new EnrollKioskError.EnrolmentDisabled();

    public static EnrollKioskError InvalidName(string reason) =>
        new EnrollKioskError.InvalidName(reason);

    public static EnrollKioskError KeycloakUnavailable(string reason) =>
        new EnrollKioskError.KeycloakUnavailable(reason);
}
