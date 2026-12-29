namespace SmartSentinelEye.EventIngestion.Application.Retention;

public enum EventMonthRemoval
{
    Removed,

    /// <summary>The month was not there any more, so it was not announced either.</summary>
    AlreadyGone,

    /// <summary>Something held the month. Waiting for it would have made arriving events wait too.</summary>
    Blocked,
}
