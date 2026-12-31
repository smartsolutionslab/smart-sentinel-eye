using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

public class S3EventDayArchiveLocationTests
{
    [Fact]
    public void A_months_location_is_what_its_archived_days_start_with()
    {
        using AmazonS3Client store = new(
            new BasicAWSCredentials("access", "secret"),
            new AmazonS3Config { ServiceURL = "http://127.0.0.1:1" });
        S3EventDayArchive archive = new(store, NullLogger<S3EventDayArchive>.Instance);

        archive.LocationOf(new EventMonth(FabIdentifier.From("munich-north"), new DateOnly(2026, 5, 1)))
            .ShouldBe(new EventArchiveLocation("event-archive", "fab=munich-north/year=2026/month=05"));
    }
}
