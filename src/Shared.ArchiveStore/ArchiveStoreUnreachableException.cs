namespace SmartSentinelEye.Shared.ArchiveStore;

/// <summary>The store refused, broke off or stayed silent, so that asking again at once would not help.</summary>
public sealed class ArchiveStoreUnreachableException(Exception innerException)
    : Exception("The archive store did not answer.", innerException);
