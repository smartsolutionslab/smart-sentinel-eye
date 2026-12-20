namespace SmartSentinelEye.Architecture.Tests;

public class IntegrationRequestBodyTests
{
    private const string File = "Camera/Sample.cs";

    [Fact]
    public void An_anonymous_body_passed_to_PostAsJsonAsync_is_counted()
    {
        var counts = Scan("""
            await client.PostAsJsonAsync("/cameras", new { name = "a" }, ct);
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void An_anonymous_body_passed_to_PutAsJsonAsync_is_counted()
    {
        var counts = Scan("""
            await client.PutAsJsonAsync("/cameras/1", new { name = "a" }, ct);
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void An_anonymous_body_passed_to_PatchAsJsonAsync_is_counted()
    {
        var counts = Scan("""
            await client.PatchAsJsonAsync("/cameras/1", new { name = "a" }, ct);
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void An_anonymous_body_passed_to_JsonContent_Create_is_counted()
    {
        var counts = Scan("""
            var content = JsonContent.Create(new { name = "a" });
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void A_body_whose_brace_opens_on_the_next_line_is_counted()
    {
        var counts = Scan("""
            await client.PostAsJsonAsync(
                "/cameras",
                new
                {
                    name = "a",
                },
                ct);
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void An_anonymous_object_inside_a_comment_is_not_counted()
    {
        var counts = Scan("""
            // await client.PostAsJsonAsync("/cameras", new { name = "a" }, ct);
            /* new { name = "a" } */
            var ok = true;
            """);

        CountOf(counts).ShouldBe(0);
    }

    [Fact]
    public void A_StringContent_body_with_application_json_is_counted()
    {
        var counts = Scan("""
            var content = new StringContent("{\"name\":\"a\"}", Encoding.UTF8, "application/json");
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void Each_body_in_a_file_is_counted_separately()
    {
        var counts = Scan("""
            await client.PostAsJsonAsync("/a", new { name = "a" }, ct);
            await client.PostAsJsonAsync("/b", new { name = "b" }, ct);
            var content = new StringContent("{}", Encoding.UTF8, "application/json");
            """);

        CountOf(counts).ShouldBe(3);
    }

    [Fact]
    public void A_file_without_a_body_is_listed_with_a_count_of_zero()
    {
        var counts = Scan("""
            var response = await client.GetAsync("/cameras", ct);
            """);

        CountOf(counts).ShouldBe(0);
    }

    [Fact]
    public void A_count_below_its_entry_fails()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [File] = 1 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(File, 2, "not yet migrated: S3")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(File);
    }

    [Fact]
    public void A_count_above_its_entry_fails()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [File] = 3 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(File, 2, "not yet migrated: S3")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(File);
    }

    [Fact]
    public void A_file_with_a_count_and_no_entry_fails()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [File] = 1 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, []);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(File);
    }

    [Fact]
    public void An_entry_for_a_missing_file_fails()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int>();

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(File, 1, "not yet migrated: S3")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(File);
    }

    [Fact]
    public void A_count_equal_to_its_entry_and_a_zero_count_without_an_entry_pass()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int>
        {
            [File] = 2,
            ["Camera/Other.cs"] = 0,
        };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(File, 2, "not yet migrated: S3")]);

        failures.ShouldBeEmpty();
    }

    // Guard: green against the skeleton (empty sources, empty entries) and stays the ratchet once the scanner exists.
    [Fact]
    public void Every_integration_test_file_holds_exactly_the_request_bodies_its_allow_list_records()
    {
        (string RelativePath, int Count, string Reason)[] entries =
        [
            .. IntegrationRequestBodyAllowListApiGateway.Entries,
            .. IntegrationRequestBodyAllowListAppHostComposition.Entries,
            .. IntegrationRequestBodyAllowListAuditObservability.Entries,
            .. IntegrationRequestBodyAllowListAutomation.Entries,
            .. IntegrationRequestBodyAllowListCameraCatalog.Entries,
            .. IntegrationRequestBodyAllowListEventIngestion.Entries,
            .. IntegrationRequestBodyAllowListFixtures.Entries,
            .. IntegrationRequestBodyAllowListIdentity.Entries,
            .. IntegrationRequestBodyAllowListLayoutComposition.Entries,
            .. IntegrationRequestBodyAllowListMessaging.Entries,
            .. IntegrationRequestBodyAllowListOverlayDesigner.Entries,
            .. IntegrationRequestBodyAllowListServiceDefaults.Entries,
            .. IntegrationRequestBodyAllowListStreamDistribution.Entries,
            .. IntegrationRequestBodyAllowListSystemVariables.Entries,
            .. IntegrationRequestBodyAllowListRoot.Entries,
        ];

        var counts = IntegrationRequestBodyScanner.Scan(IntegrationRequestBodyScanner.ReadSources());
        var failures = IntegrationRequestBodyScanner.Compare(counts, entries);

        failures.ShouldBeEmpty(string.Join(Environment.NewLine, failures));
    }

    private static IReadOnlyDictionary<string, int> Scan(string source) =>
        IntegrationRequestBodyScanner.Scan(new Dictionary<string, string> { [File] = source });

    private static int CountOf(IReadOnlyDictionary<string, int> counts)
    {
        counts.ShouldContainKey(File);
        return counts[File];
    }
}
