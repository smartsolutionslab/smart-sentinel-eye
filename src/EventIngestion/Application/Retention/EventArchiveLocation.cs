namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>Where a month's archived days are: every one starts with the prefix.</summary>
public sealed record EventArchiveLocation(string Container, string PathPrefix);
