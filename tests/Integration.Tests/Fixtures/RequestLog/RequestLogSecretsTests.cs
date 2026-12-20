using System.Net.Http.Headers;
using System.Text;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
public class RequestLogSecretsTests
{
    private const string Signature = "c2lnbmF0dXJlLW5vdC1yZWFs";

    [Fact]
    public async Task A_string_under_a_secret_member_name_at_any_depth_is_written_as_a_numbered_secret_role()
    {
        using RequestLogRig rig = new();
        const string json = """
            {"password":"hunter2","Secret":"s3","clientSecret":"cs-one","client_secret":"cs-two","TOKEN":"plain-token",
             "name":"keep","nested":{"deep":[{"Password":"hunter3"}]}}
            """;

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/integrations", json));

        var body = RequestLogRig.Only(lines)["body"]!;
        body["password"]!.GetValue<string>().ShouldBe("<secret#1>");
        body["Secret"]!.GetValue<string>().ShouldBe("<secret#2>");
        body["clientSecret"]!.GetValue<string>().ShouldBe("<secret#3>");
        body["client_secret"]!.GetValue<string>().ShouldBe("<secret#4>");
        body["TOKEN"]!.GetValue<string>().ShouldBe("<secret#5>");
        body["nested"]!["deep"]![0]!["Password"]!.GetValue<string>().ShouldBe("<secret#6>");
        body["name"]!.GetValue<string>().ShouldBe("keep");
    }

    [Fact]
    public async Task No_raw_value_under_a_secret_member_name_survives_in_the_log()
    {
        using RequestLogRig rig = new();
        const string json = """{"password":"hunter2","clientSecret":"cs-one","nested":{"token":"plain-token"}}""";

        await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/integrations", json));

        var log = rig.RawLog();
        foreach (var secret in new[] { "hunter2", "cs-one", "plain-token" })
        {
            log.ShouldNotContain(secret);
        }
    }

    [Fact]
    public async Task The_same_secret_value_keeps_its_number_and_another_value_gets_the_next()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            "/integrations",
            """{"password":"hunter2","secret":"hunter2","token":"other-value"}"""));

        var body = RequestLogRig.Only(lines)["body"]!;
        body["password"]!.GetValue<string>().ShouldBe("<secret#1>");
        body["secret"]!.GetValue<string>().ShouldBe("<secret#1>");
        body["token"]!.GetValue<string>().ShouldBe("<secret#2>");
    }

    [Fact]
    public async Task A_query_parameter_with_a_secret_name_is_written_as_a_numbered_secret_role_and_the_others_stay_exact()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            using var response = await client.GetAsync(
                "https://x.test/hooks?token=abc-one&password=hunter2&secret=s-three&client_secret=cs-four&clientSecret=cs-five&keep=1&Token=abc-one");
        });

        RequestLogRig.Only(lines)["query"]!.GetValue<string>().ShouldBe(
            "token=<secret#1>&password=<secret#2>&secret=<secret#3>&client_secret=<secret#4>&clientSecret=<secret#5>&keep=1&Token=<secret#1>");
        var log = rig.RawLog();
        foreach (var secret in new[] { "abc-one", "hunter2", "s-three", "cs-four", "cs-five" })
        {
            log.ShouldNotContain(secret);
        }
    }

    // Guard, green today: a token that is a JWT keeps its jwt role.
    [Fact]
    public async Task A_token_member_holding_a_JWT_keeps_its_jwt_role()
    {
        using RequestLogRig rig = new();
        var token = Jwt("""{"preferred_username":"operator"}""");

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/a", $$"""{"token":"{{token}}"}"""));

        RequestLogRig.Only(lines)["body"]!["token"]!.GetValue<string>().ShouldBe("<jwt:operator#1>");
    }

    private static string Jwt(string payload)
    {
        static string Encode(string text) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return $"{Encode("""{"alg":"none","typ":"JWT"}""")}.{Encode(payload)}.{Signature}";
    }
}
