using System.Data.Common;
using Amazon.Runtime;
using Amazon.S3;

namespace SmartSentinelEye.Shared.ArchiveStore;

/// <summary>Turns an operator's connection string into a client of the archive store.</summary>
public static class ArchiveStoreAccess
{
    private const string Endpoint = "Endpoint";
    private const string AccessKey = "AccessKey";
    private const string SecretKey = "SecretKey";

    public static AmazonS3Client CreateClient(string connectionName, string connectionString)
    {
        var parts = Parse(connectionName, connectionString);
        List<string> missing = [.. new[] { Endpoint, AccessKey, SecretKey }.Where(part => ValueOf(parts, part).Length == 0)];
        if (missing.Count > 0)
        {
            throw Wrong(connectionName, $"lacks {string.Join(" and ", missing)}");
        }

        if (!Uri.TryCreate(ValueOf(parts, Endpoint), UriKind.Absolute, out var address)
            || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
        {
            throw Wrong(connectionName, $"has an {Endpoint} that is no http or https address");
        }

        // Given keys and a given address keep the SDK from looking for either elsewhere, such as in a cloud.
        return new AmazonS3Client(
            new BasicAWSCredentials(ValueOf(parts, AccessKey), ValueOf(parts, SecretKey)),
            new AmazonS3Config
            {
                ServiceURL = address.ToString(),
                IgnoreConfiguredEndpointUrls = true,
                UseFIPSEndpoint = false, // With either of these from the environment, every request fails.
                UseDualstackEndpoint = false,
                DefaultConfigurationMode = DefaultConfigurationMode.Standard,
                ForcePathStyle = true,
                AuthenticationRegion = "us-east-1",
                Timeout = TimeSpan.FromMinutes(2), // The SDK's own is longer than three weeks.
                MaxErrorRetry = 2,
            });
    }

    private static DbConnectionStringBuilder Parse(string connectionName, string connectionString)
    {
        try
        {
            return new DbConnectionStringBuilder { ConnectionString = connectionString };
        }
        catch (ArgumentException)
        {
            throw Wrong(connectionName, "is not of the form 'Endpoint=…;AccessKey=…;SecretKey=…'");
        }
    }

    private static string ValueOf(DbConnectionStringBuilder parts, string name) =>
        parts.TryGetValue(name, out var value) ? value.ToString()!.Trim() : string.Empty;

    // Never with a value: it may hold the secret key.
    private static InvalidOperationException Wrong(string connectionName, string what) =>
        new($"The connection string '{connectionName}' {what}.");
}
