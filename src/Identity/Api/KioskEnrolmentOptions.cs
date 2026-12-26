namespace SmartSentinelEye.Identity.Api;

public sealed class KioskEnrolmentOptions
{
    public const string SectionName = "Identity:KioskEnrolment";

    // Off unless a deployment asks: nothing consumes the secret an enrolment reveals.
    public bool Enabled { get; set; }
}
