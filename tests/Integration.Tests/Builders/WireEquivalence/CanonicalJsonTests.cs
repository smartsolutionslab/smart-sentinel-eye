using Shouldly;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

[Trait("Category", "FixtureLogic")]
public sealed class CanonicalJsonTests
{
    private static readonly WireRules AbsentEqualsNullOnInitialValue = new(["initialValue"], []);

    private static readonly WireRules AbsentEqualsNullOnTileOverlay = new(["tiles[].overlayIdentifier"], []);

    private static readonly WireRules PayloadVerbatim = new([], ["payload"]);

    [Fact]
    public void Reordered_members_are_equal()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"name":"Cam","rtspUrl":"rtsp://host/a"}""",
            """{"rtspUrl":"rtsp://host/a","name":"Cam"}""",
            WireRules.None);

        equivalent.ShouldBeTrue("members are bound by name, so their order is not part of the wire");
    }

    [Fact]
    public void Reordered_members_inside_a_nested_object_are_equal()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"outer":{"a":1,"b":2}}""",
            """{"outer":{"b":2,"a":1}}""",
            WireRules.None);

        equivalent.ShouldBeTrue("order is normalised at every depth outside a verbatim member");
    }

    [Fact]
    public void An_escaped_string_equals_its_literal()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"name":"A\u0026B"}""",
            """{"name":"A&B"}""",
            WireRules.None);

        equivalent.ShouldBeTrue("strings compare by decoded value");
    }

    [Fact]
    public void Strings_with_different_decoded_values_are_different()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"name":"A\u0026B"}""",
            """{"name":"A&C"}""",
            WireRules.None);

        equivalent.ShouldBeFalse("only the escaping is normalised, not the text");
    }

    [Fact]
    public void An_absent_member_equals_null_on_an_absent_equals_null_path()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"name":"V"}""",
            """{"name":"V","initialValue":null}""",
            AbsentEqualsNullOnInitialValue);

        equivalent.ShouldBeTrue("a listed member binds identically absent or null");
    }

    [Fact]
    public void A_null_member_equals_absent_on_an_absent_equals_null_path()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"name":"V","initialValue":null}""",
            """{"name":"V"}""",
            AbsentEqualsNullOnInitialValue);

        equivalent.ShouldBeTrue("the allowance is symmetric");
    }

    [Fact]
    public void An_absent_member_equals_null_on_a_path_inside_an_array_element()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"tiles":[{"row":0}]}""",
            """{"tiles":[{"row":0,"overlayIdentifier":null}]}""",
            AbsentEqualsNullOnTileOverlay);

        equivalent.ShouldBeTrue("a path with [] applies to every element of the array");
    }

    [Fact]
    public void An_absent_member_differs_from_null_when_the_path_is_not_listed()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"name":"V"}""",
            """{"name":"V","initialValue":null}""",
            WireRules.None);

        equivalent.ShouldBeFalse("with no wire file an endpoint gets no allowance");
    }

    [Fact]
    public void An_absent_member_differs_from_null_on_a_path_other_than_the_listed_one()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"name":"V"}""",
            """{"name":"V","truthyLabel":null}""",
            AbsentEqualsNullOnInitialValue);

        equivalent.ShouldBeFalse("the allowance is per path");
    }

    [Fact]
    public void A_null_member_differs_from_a_present_value_on_an_absent_equals_null_path()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"initialValue":null}""",
            """{"initialValue":"x"}""",
            AbsentEqualsNullOnInitialValue);

        equivalent.ShouldBeFalse("only absence is treated as null");
    }

    [Fact]
    public void Member_order_inside_a_verbatim_member_is_kept()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"kind":"k","payload":{"a":1,"b":2}}""",
            """{"kind":"k","payload":{"b":2,"a":1}}""",
            PayloadVerbatim);

        equivalent.ShouldBeFalse("a verbatim member is re-serialised as written by the server");
    }

    [Fact]
    public void Members_around_a_verbatim_member_may_still_be_reordered()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"kind":"k","payload":{"a":1,"b":2}}""",
            """{"payload":{"a":1,"b":2},"kind":"k"}""",
            PayloadVerbatim);

        equivalent.ShouldBeTrue("only the inside of the verbatim member is order-sensitive");
    }

    [Fact]
    public void Member_order_inside_a_nested_object_is_normalised_when_the_path_is_not_verbatim()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"payload":{"a":1,"b":2}}""",
            """{"payload":{"b":2,"a":1}}""",
            WireRules.None);

        equivalent.ShouldBeTrue("verbatim is opt-in per path");
    }

    [Fact]
    public void A_decimal_with_a_different_scale_is_different()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"ratio":0.5}""",
            """{"ratio":0.50}""",
            WireRules.None);

        equivalent.ShouldBeFalse("numbers compare by token text because the fingerprint keeps scale");
    }

    [Fact]
    public void An_integer_differs_from_the_same_number_written_with_a_fraction()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"fontSizePx":48}""",
            """{"fontSizePx":48.0}""",
            WireRules.None);

        equivalent.ShouldBeFalse("numbers compare by token text");
    }

    [Fact]
    public void Identical_numbers_are_equal()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"ratio":0.5,"fontSizePx":48}""",
            """{"ratio":0.5,"fontSizePx":48}""",
            WireRules.None);

        equivalent.ShouldBeTrue("the same token text is the same number");
    }

    [Fact]
    public void Arrays_compare_in_order()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"ids":[1,2]}""",
            """{"ids":[2,1]}""",
            WireRules.None);

        equivalent.ShouldBeFalse("array order is part of the wire");
    }

    [Fact]
    public void Arrays_of_objects_compare_in_order_with_members_normalised_inside_each_element()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"tiles":[{"row":0,"col":1},{"row":2,"col":3}]}""",
            """{"tiles":[{"col":1,"row":0},{"col":3,"row":2}]}""",
            WireRules.None);

        equivalent.ShouldBeTrue("order is normalised inside each element, not between elements");
    }

    [Fact]
    public void Identical_documents_are_equal()
    {
        var document = """{"name":"Cam","tiles":[{"row":0}],"ratio":0.5}""";

        CanonicalJson.AreEquivalent(document, document, WireRules.None).ShouldBeTrue();
    }

    [Fact]
    public void A_missing_member_is_different()
    {
        var equivalent = CanonicalJson.AreEquivalent(
            """{"name":"Cam","rtspUrl":"rtsp://host/a"}""",
            """{"name":"Cam"}""",
            WireRules.None);

        equivalent.ShouldBeFalse("a dropped member changes the request");
    }
}
