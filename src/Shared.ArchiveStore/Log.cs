using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.Shared.ArchiveStore;

internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "The unfinished upload of {Key} could not be aborted. Its parts take up space in the archive store until someone clears them.")]
    public static partial void ArchiveUploadNotAborted(this ILogger logger, Exception exception, string key);
}
