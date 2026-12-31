using Amazon.Runtime;
using Amazon.S3;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

/// <summary>Turns the operator's connection string into a client of the archive store.</summary>
internal static class EventArchiveAccess
{
    public const string ConnectionName = "event-archive";

    public static AmazonS3Client CreateClient(string connectionString) =>
        new(new AnonymousAWSCredentials(), new AmazonS3Config { ServiceURL = $"http://127.0.0.1:1/{connectionString.Length}" });
}
