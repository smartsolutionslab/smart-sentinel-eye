namespace SmartSentinelEye.Architecture.Tests;

public class IntegrationRequestBodyTests
{
    private const string SamplePath = "Camera/Sample.cs";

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

    [Theory]
    [InlineData("var s = \"new { a = 1 }\";")]
    [InlineData("var s = @\"new { a = 1 }\";")]
    [InlineData("var s = \"\"\"new { a = 1 }\"\"\";")]
    [InlineData("var s = $\"\"\"new { a } rest\"\"\";")]
    public void An_anonymous_object_inside_a_string_literal_is_not_counted(string source)
    {
        var counts = Scan(source);

        CountOf(counts).ShouldBe(0);
    }

    [Fact]
    public void A_body_after_a_quoted_URL_on_the_same_line_is_counted()
    {
        var counts = Scan("""
            var url = "http://x"; await client.PostAsJsonAsync(url, new { a = 1 }, ct);
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void A_body_after_a_quote_char_literal_on_the_same_line_is_counted()
    {
        var counts = Scan("""
            var quote = '"'; await client.PostAsJsonAsync("/a", new { a = 1 }, ct);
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
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 1 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(SamplePath, 2, "not yet migrated: S3")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
    }

    [Fact]
    public void A_count_above_its_entry_fails()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 3 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(SamplePath, 2, "not yet migrated: S3")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
    }

    [Fact]
    public void A_file_with_a_count_and_no_entry_fails()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 1 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, []);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
    }

    [Fact]
    public void An_entry_for_a_missing_file_fails()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int>();

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(SamplePath, 1, "not yet migrated: S3")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
    }

    [Fact]
    public void A_count_equal_to_its_entry_and_a_zero_count_without_an_entry_pass()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int>
        {
            [SamplePath] = 2,
            ["Camera/Other.cs"] = 0,
        };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(SamplePath, 2, "not yet migrated: S3")]);

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void A_target_typed_StringContent_body_with_application_json_is_counted()
    {
        var counts = Scan("""
            using StringContent body = new("{\"name\":\"x\"}", Encoding.UTF8, "application/json");
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void A_target_typed_StringContent_in_an_expression_bodied_helper_is_counted()
    {
        var counts = Scan("""
            private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void A_semicolon_inside_the_JSON_literal_does_not_end_the_StringContent_match()
    {
        var counts = Scan("""
            var content = new StringContent("{\"a\":\"x;y\"}", Encoding.UTF8, "application/json");
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void A_StringContent_media_type_with_a_charset_parameter_is_counted()
    {
        var counts = Scan("""
            var content = new StringContent(json, Encoding.UTF8, "application/json; charset=utf-8");
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void A_StringContent_media_type_given_as_MediaTypeNames_is_counted()
    {
        var counts = Scan("""
            var content = new StringContent(json, Encoding.UTF8, MediaTypeNames.Application.Json);
            """);

        CountOf(counts).ShouldBe(1);
    }

    // Guard: green today; an envelope's content type is not a request body.
    [Fact]
    public void A_Wolverine_envelope_with_a_JSON_content_type_is_not_counted()
    {
        var counts = Scan("""
            var envelope = new Envelope { ContentType = "application/json" };
            """);

        CountOf(counts).ShouldBe(0);
    }

    [Fact]
    public void A_body_after_a_quoted_URL_inside_an_interpolation_hole_on_the_same_line_is_counted()
    {
        var counts = Scan("""
            var url = $"{baseUrl ?? "http://h"}"; await client.PostAsJsonAsync(url, new { a = 1 }, ct);
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void An_anonymous_object_inside_an_interpolation_hole_is_counted()
    {
        var counts = Scan("""
            var text = $"{Describe(new { a = 1 })}";
            """);

        CountOf(counts).ShouldBe(1);
    }

    // Guard: green today; the char literal is read as a literal here, and this pins it once holes are parsed.
    [Fact]
    public void A_body_after_a_char_literal_quote_inside_a_hole_and_a_block_comment_is_counted()
    {
        var counts = Scan("""
            var text = $"{Quote('"')}"; /* note */ await client.PostAsJsonAsync("/a", new { a = 1 }, ct);
            /* later */
            var ok = true;
            """);

        CountOf(counts).ShouldBe(1);
    }

    [Fact]
    public void Several_entries_for_one_file_add_up_and_match_the_count()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 3 };

        var failures = IntegrationRequestBodyScanner.Compare(
            counts,
            [(SamplePath, 2, "not yet migrated: S6"), (SamplePath, 1, "raw: spec 006")]);

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void Several_entries_for_one_file_that_sum_to_more_than_the_count_fail()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 2 };

        var failures = IntegrationRequestBodyScanner.Compare(
            counts,
            [(SamplePath, 2, "not yet migrated: S6"), (SamplePath, 1, "raw: spec 006")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
    }

    [Theory]
    [InlineData("misc")]
    [InlineData("")]
    [InlineData("not yet migrated: soon")]
    [InlineData("non-request: ")]
    [InlineData("raw: spec")]
    public void An_entry_whose_reason_is_outside_the_closed_vocabulary_fails(string reason)
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 1 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(SamplePath, 1, reason)]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
    }

    // Guard: green today, because Compare does not read the reason; it pins the accepted forms.
    [Theory]
    [InlineData("raw: spec 006")]
    [InlineData("third-party: Keycloak admin")]
    [InlineData("third-party: MediaMTX")]
    [InlineData("third-party: RabbitMQ management")]
    [InlineData("non-request: a Wolverine envelope")]
    [InlineData("not yet migrated: S6")]
    public void An_entry_whose_reason_is_in_the_closed_vocabulary_passes(string reason)
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 1 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(SamplePath, 1, reason)]);

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void A_count_below_its_entry_says_to_lower_the_entry_to_the_new_count()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 3 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(SamplePath, 5, "not yet migrated: S3")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
        failures[0].ShouldContain("lower");
        failures[0].ShouldContain("3");
    }

    [Fact]
    public void A_count_above_its_entry_says_to_build_the_body_with_a_builder()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 3 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, [(SamplePath, 2, "not yet migrated: S3")]);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
        failures[0].ShouldContain("build it with a builder");
    }

    [Fact]
    public void A_count_with_no_entry_says_to_build_the_body_with_a_builder()
    {
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int> { [SamplePath] = 1 };

        var failures = IntegrationRequestBodyScanner.Compare(counts, []);

        failures.ShouldHaveSingleItem();
        failures[0].ShouldContain(SamplePath);
        failures[0].ShouldContain("build it with a builder");
    }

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
        IntegrationRequestBodyScanner.Scan(new Dictionary<string, string> { [SamplePath] = source });

    private static int CountOf(IReadOnlyDictionary<string, int> counts)
    {
        counts.ShouldContainKey(SamplePath);
        return counts[SamplePath];
    }
}
