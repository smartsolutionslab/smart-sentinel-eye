namespace SmartSentinelEye.Shared.Contracts.EventIngestion;

/// <summary>
/// Integration event raised by EventIngestion when one fab's calendar month of
/// events (UTC, by arrival) has left Postgres for the archive. The audit trail
/// keeps it as the pointer to where the events went.
/// </summary>
/// <param name="MonthStart">First instant of the month.</param>
/// <param name="MonthEnd">First instant after the month.</param>
/// <param name="ArchivePathPrefix">What every archived day of this month starts with, inside the container.</param>
public sealed record EventMonthArchivedV1(
    string Fab,
    DateTimeOffset MonthStart,
    DateTimeOffset MonthEnd,
    long EventCount,
    string ArchiveContainer,
    string ArchivePathPrefix,
    EventMetadata Metadata) : IIntegrationEvent;
