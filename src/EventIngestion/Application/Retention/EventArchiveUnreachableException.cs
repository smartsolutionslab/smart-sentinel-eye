namespace SmartSentinelEye.EventIngestion.Application.Retention;

public sealed class EventArchiveUnreachableException(Exception innerException)
    : Exception("The event archive did not answer.", innerException);
