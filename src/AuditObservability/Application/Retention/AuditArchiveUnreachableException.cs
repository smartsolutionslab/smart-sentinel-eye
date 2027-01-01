namespace SmartSentinelEye.AuditObservability.Application.Retention;

public sealed class AuditArchiveUnreachableException(Exception innerException)
    : Exception("The audit archive did not answer.", innerException);
