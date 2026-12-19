using System.Net.Http.Headers;
using System.Text;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
public class RequestLogRolesTests
{
    private const string First = "0194f2a1-7b3c-7d4e-8a5f-1b2c3d4e5f60";
    private const string Second = "0194f2a1-7b3c-7d4e-8a5f-1b2c3d4e5f61";
    private const string Third = "0194f2a17b3c7d4e8a5f1b2c3d4e5f62";
    private const string Signature = "c2lnbmF0dXJlLW5vdC1yZWFs";

    [Fact]
    public async Task An_identifier_is_written_by_order_of_first_appearance_and_repeats_keep_their_number()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            $"/cameras/{First}",
            $$"""{"id":"{{First}}","again":"{{First}}","other":"{{Second}}","compact":"{{Third}}","empty":"{{Guid.Empty}}"}"""));

        var body = RequestLogRig.Only(lines)["body"]!;
        RequestLogRig.Only(lines)["path"]!.GetValue<string>().ShouldBe("/cameras/<id#1>");
        body["id"]!.GetValue<string>().ShouldBe("<id#1>");
        body["again"]!.GetValue<string>().ShouldBe("<id#1>");
        body["other"]!.GetValue<string>().ShouldBe("<id#2>");
        body["compact"]!.GetValue<string>().ShouldBe("<id#3>");
        body["empty"]!.GetValue<string>().ShouldBe("00000000-0000-0000-0000-000000000000");
    }

    [Fact]
    public async Task A_reference_that_changes_identity_between_requests_shows_as_the_next_number()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            await RequestLogRig.PostJsonAsync(client, "/walls", $$"""{"layout":"{{First}}"}""");
            await RequestLogRig.PostJsonAsync(client, "/walls", $$"""{"layout":"{{First}}"}""");
            await RequestLogRig.PostJsonAsync(client, "/walls", $$"""{"layout":"{{Second}}"}""");
        });

        lines.Select(line => line["body"]!["layout"]!.GetValue<string>()).ShouldBe(["<id#1>", "<id#1>", "<id#2>"]);
    }

    [Fact]
    public async Task Numbering_starts_again_in_the_next_test()
    {
        using RequestLogRig rig = new();

        await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/walls", $$"""{"layout":"{{First}}"}"""));
        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/walls", $$"""{"layout":"{{Second}}"}"""));

        lines.Select(line => line["body"]!["layout"]!.GetValue<string>()).ShouldBe(["<id#1>", "<id#1>"]);
    }

    [Fact]
    public async Task A_sliced_identifier_keeps_the_text_around_it_and_names_the_length_of_the_run()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            "/cameras",
            """{"name":"Cam-9f8e7d6c5b4a","same":"Cam-9f8e7d6c5b4a","short":"Cam-9f8e"}"""));

        var body = RequestLogRig.Only(lines)["body"]!;
        body["name"]!.GetValue<string>().ShouldBe("Cam-<hex12#1>");
        body["same"]!.GetValue<string>().ShouldBe("Cam-<hex12#1>");
        body["short"]!.GetValue<string>().ShouldBe("Cam-9f8e", "a run shorter than 8 digits is not a sliced identifier.");
    }

    [Fact]
    public async Task An_instant_is_written_by_order_of_first_appearance()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            "/events",
            """{"at":"2026-12-19T10:11:12.1234567+00:00","later":"2026-12-19T10:11:13Z","again":"2026-12-19T10:11:12.1234567+00:00"}"""));

        var body = RequestLogRig.Only(lines)["body"]!;
        body["at"]!.GetValue<string>().ShouldBe("<instant#1>");
        body["later"]!.GetValue<string>().ShouldBe("<instant#2>");
        body["again"]!.GetValue<string>().ShouldBe("<instant#1>");
    }

    [Fact]
    public async Task A_bearer_that_is_a_JWT_is_written_as_its_principal()
    {
        using RequestLogRig rig = new();
        var token = Jwt("""{"preferred_username":"operator","azp":"management-web"}""");

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            "/layouts",
            "{}",
            headers => headers.Authorization = new AuthenticationHeaderValue("Bearer", token)));

        RequestLogRig.Only(lines)["headers"]!["authorization"]!.GetValue<string>().ShouldBe("jwt:operator");
    }

    [Fact]
    public async Task A_JWT_without_a_username_is_written_as_its_authorised_party_with_a_generated_name_numbered()
    {
        using RequestLogRig rig = new();
        var token = Jwt($$"""{"azp":"client-{{First}}"}""");

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            "/layouts",
            "{}",
            headers => headers.Authorization = new AuthenticationHeaderValue("Bearer", token)));

        RequestLogRig.Only(lines)["headers"]!["authorization"]!.GetValue<string>().ShouldBe("jwt:client-<id#1>");
    }

    [Fact]
    public async Task A_bearer_that_is_not_a_JWT_is_a_numbered_secret()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            await RequestLogRig.PostJsonAsync(client, "/ingest", "{}", headers => headers.Authorization = new AuthenticationHeaderValue("Bearer", "whk_live_a1b2c3"));
            await RequestLogRig.PostJsonAsync(client, "/ingest", "{}", headers => headers.Authorization = new AuthenticationHeaderValue("Bearer", "whk_live_d4e5f6"));
        });

        lines.Select(line => line["headers"]!["authorization"]!.GetValue<string>()).ShouldBe(["<secret#1>", "<secret#2>"]);
    }

    [Fact]
    public async Task A_JWT_inside_a_body_is_written_as_a_numbered_principal()
    {
        using RequestLogRig rig = new();
        var token = Jwt("""{"preferred_username":"kiosk-7"}""");

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/streams/authorize", $$"""{"token":"{{token}}"}"""));

        var written = RequestLogRig.Only(lines)["body"]!["token"]!.GetValue<string>();
        written.ShouldStartWith("<jwt:");
        written.ShouldContain("kiosk-7");
        written.ShouldEndWith("#1>");
    }

    [Fact]
    public async Task Basic_credentials_are_written_as_their_user_alone()
    {
        using RequestLogRig rig = new();
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes("simulator:hunter2"));

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            "/token",
            "{}",
            headers => headers.Authorization = new AuthenticationHeaderValue("Basic", credentials)));

        RequestLogRig.Only(lines)["headers"]!["authorization"]!.GetValue<string>().ShouldBe("basic:simulator");
    }

    [Fact]
    public async Task An_idempotency_key_is_written_by_order_of_first_appearance()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            await RequestLogRig.PostJsonAsync(client, "/cameras", "{}", headers => headers.TryAddWithoutValidation("Idempotency-Key", "retry-one"));
            await RequestLogRig.PostJsonAsync(client, "/cameras", "{}", headers => headers.TryAddWithoutValidation("Idempotency-Key", "retry-one"));
            await RequestLogRig.PostJsonAsync(client, "/cameras", "{}", headers => headers.TryAddWithoutValidation("Idempotency-Key", "retry-two"));
        });

        lines.Select(line => line["headers"]!["idempotency-key"]!.GetValue<string>()).ShouldBe(["<key#1>", "<key#1>", "<key#2>"]);
    }

    [Fact]
    public async Task The_last_octet_of_a_generated_camera_address_is_written_by_order_of_first_appearance()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            "/cameras",
            """{"address":"rtsp://10.0.5.77/h264","again":"rtsp://10.0.5.77/h264","other":"rtsp://10.0.5.12/h264"}"""));

        var body = RequestLogRig.Only(lines)["body"]!;
        body["address"]!.GetValue<string>().ShouldBe("rtsp://10.0.5.<octet#1>/h264");
        body["again"]!.GetValue<string>().ShouldBe("rtsp://10.0.5.<octet#1>/h264");
        body["other"]!.GetValue<string>().ShouldBe("rtsp://10.0.5.<octet#2>/h264");
    }

    [Fact]
    public async Task No_raw_bearer_credential_key_or_JWT_survives_in_the_log()
    {
        using RequestLogRig rig = new();
        var token = Jwt("""{"preferred_username":"operator"}""");
        var bodyToken = Jwt("""{"preferred_username":"kiosk-7"}""");
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes("simulator:hunter2"));

        var lines = await rig.RecordAsync(async client =>
        {
            await RequestLogRig.PostJsonAsync(client, "/a", $$"""{"token":"{{bodyToken}}"}""", headers =>
            {
                headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                headers.TryAddWithoutValidation("Idempotency-Key", "key-value-1");
            });
            await RequestLogRig.PostJsonAsync(client, "/b", "{}", headers => headers.Authorization = new AuthenticationHeaderValue("Bearer", "whk_live_a1b2c3"));
            await RequestLogRig.PostJsonAsync(client, "/c", "{}", headers => headers.Authorization = new AuthenticationHeaderValue("Basic", credentials));
        });

        lines.Count.ShouldBe(3);
        var log = rig.RawLog();
        foreach (var secret in new[] { token, bodyToken, Signature, "whk_live_a1b2c3", credentials, "hunter2", "key-value-1" })
        {
            log.ShouldNotContain(secret);
        }
    }

    private static string Jwt(string payload)
    {
        static string Encode(string text) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return $"{Encode("""{"alg":"none","typ":"JWT"}""")}.{Encode(payload)}.{Signature}";
    }
}
