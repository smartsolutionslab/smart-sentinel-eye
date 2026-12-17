namespace SmartSentinelEye.AppHost;

// Publish mode is what a deployment runs, so the stores get a data volume there (it keeps
// RabbitMQ's data only under a stable hostname); the persistent lifetime and pgAdmin stay
// developer-only (DeveloperLanePersistence).
internal static class PublishLanePersistence
{
    internal static void WithPostgresPublishLaneDataVolume(
        this IResourceBuilder<PostgresServerResource> postgres,
        bool isPublishMode)
    {
        if (isPublishMode)
        {
            postgres.WithDataVolume();
        }
    }

    // Aspire pins the node name in run mode only, so in publish the volume keeps the broker
    // across a recreate only when the hostname is stable.
    internal static void WithRabbitMqPublishLaneDataVolume(
        this IResourceBuilder<RabbitMQServerResource> rabbitmq,
        bool isPublishMode)
    {
        if (isPublishMode)
        {
            rabbitmq.WithDataVolume();
        }
    }
}
