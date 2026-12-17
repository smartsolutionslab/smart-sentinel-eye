namespace SmartSentinelEye.AppHost;

// Publish mode is what a deployment runs, so the stores keep their data there; the
// persistent lifetime and pgAdmin stay developer-only (DeveloperLanePersistence).
internal static class PublishLanePersistence
{
    internal static void WithPostgresPublishLaneDataVolume(
        this IResourceBuilder<PostgresServerResource> postgres,
        bool isRunMode)
    {
        if (!isRunMode)
        {
            postgres.WithDataVolume();
        }
    }

    internal static void WithRabbitMqPublishLaneDataVolume(
        this IResourceBuilder<RabbitMQServerResource> rabbitmq,
        bool isRunMode)
    {
        if (!isRunMode)
        {
            rabbitmq.WithDataVolume();
        }
    }
}
