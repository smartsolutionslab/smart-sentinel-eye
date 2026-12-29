using Azure.Storage.Blobs;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

public class BlobEventDayArchiveLocationTests
{
    [Fact]
    public void A_months_location_is_what_its_archived_days_start_with()
    {
        BlobEventDayArchive archive = new(new BlobServiceClient(new Uri("http://127.0.0.1:1/account")));

        archive.LocationOf(new EventMonth(FabIdentifier.From("munich-north"), new DateOnly(2026, 5, 1)))
            .ShouldBe(new EventArchiveLocation("event-archive", "fab=munich-north/year=2026/month=05"));
    }
}
