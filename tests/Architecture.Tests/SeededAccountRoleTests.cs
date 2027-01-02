using System.Text.Json.Nodes;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// ADR-0217: an account's realm role decides what it may do, so a role that arrives by a side
/// door (a fab group, a composite, the default role) would give a wall display write rights.
/// </summary>
public class SeededAccountRoleTests
{
    private static readonly string[] Wall = ["offline_access", "user"];
    private static readonly string[] Operator = ["operator", "user"];
    private static readonly string[] Admin = ["admin", "user"];
    private static readonly string[] NothingAssigned = ["user"];

    private static readonly Dictionary<string, string[]> ExpectedRoles = new()
    {
        ["wall-munich"] = Wall,
        ["wall-dresden"] = Wall,
        ["wall-berlin"] = Wall,
        ["wall-hamburg"] = Wall,
        ["operator"] = Operator,
        ["op-3@munich.test"] = Operator,
        ["op-dresden@dresden.test"] = Operator,
        ["op-berlin@berlin.test"] = Operator,
        ["op-hamburg@hamburg.test"] = Operator,
        ["op-multi@smart-sentinel-eye.test"] = Operator,
        ["admin"] = Admin,
        ["admin@munich.test"] = Admin,
        ["admin@dresden.test"] = Admin,
        ["admin@berlin.test"] = Admin,
        ["admin@hamburg.test"] = Admin,
        ["admin-multi@smart-sentinel-eye.test"] = Admin,
        ["service-account-integration-test-admin"] = Admin,
        ["service-account-scenario-simulator"] = Admin,
        ["service-account-migration-runner"] =
            ["realm-management/manage-realm", "realm-management/query-groups", "realm-management/view-users", "user"],
        ["service-account-identity-admin"] =
        [
            "realm-management/manage-users", "realm-management/query-clients", "realm-management/query-groups",
            "realm-management/query-users", "realm-management/view-users", "user",
        ],
        ["service-account-event-ingestion"] = NothingAssigned,
        ["service-account-revocation-list-reader"] = NothingAssigned,
    };

    [Fact]
    public void Every_seeded_account_has_the_roles_it_is_meant_to_have_and_no_other()
    {
        Deviations(RealmGrantGraph.ReadRealm()).ShouldBeEmpty();
    }

    [Fact]
    public void An_account_created_without_naming_a_role_has_the_user_role_only()
    {
        RealmGrantGraph.RolesOfANewAccount(RealmGrantGraph.ReadRealm()).ShouldBe(["user"]);
    }

    [Fact]
    public void A_role_on_a_fab_group_is_reported_for_its_wall()
    {
        var realm = RealmGrantGraph.ReadRealm();
        var munich = realm["groups"]![0]!["subGroups"]!.AsArray().Single(group => group!["name"]!.GetValue<string>() == "munich")!;
        munich["realmRoles"] = new JsonArray("operator");

        Deviations(realm).ShouldContain("wall-munich has offline_access, operator, user");
    }

    [Fact]
    public void A_role_on_the_parent_of_the_fab_groups_is_reported_for_every_wall()
    {
        var realm = RealmGrantGraph.ReadRealm();
        realm["groups"]![0]!["realmRoles"] = new JsonArray("operator");

        Deviations(realm).Count(deviation => deviation.StartsWith("wall-", StringComparison.Ordinal)).ShouldBe(4);
    }

    [Fact]
    public void A_role_inside_the_user_role_is_reported_for_a_wall_and_for_a_new_account()
    {
        var realm = RealmGrantGraph.ReadRealm();
        var user = realm["roles"]!["realm"]!.AsArray().Single(role => role!["name"]!.GetValue<string>() == "user")!;
        user["composites"] = new JsonObject { ["realm"] = new JsonArray("operator") };

        Deviations(realm).ShouldContain("wall-munich has offline_access, operator, user");
        RealmGrantGraph.RolesOfANewAccount(realm).ShouldContain("operator");
    }

    [Fact]
    public void A_second_default_role_is_reported_for_a_wall_and_for_a_new_account()
    {
        var realm = RealmGrantGraph.ReadRealm();
        realm["defaultRoles"]!.AsArray().Add("operator");

        Deviations(realm).ShouldContain("wall-munich has offline_access, operator, user");
        RealmGrantGraph.RolesOfANewAccount(realm).ShouldContain("operator");
    }

    [Fact]
    public void A_role_on_a_default_group_is_reported_for_a_new_account()
    {
        var realm = RealmGrantGraph.ReadRealm();
        realm["groups"]!.AsArray().Add(new JsonObject { ["name"] = "operators", ["realmRoles"] = new JsonArray("operator") });
        realm["defaultGroups"] = new JsonArray("/operators");

        RealmGrantGraph.RolesOfANewAccount(realm).ShouldContain("operator");
    }

    /// <summary>Whoever may manage users can give itself the role <c>admin</c>.</summary>
    [Fact]
    public void A_right_to_manage_users_inside_the_operator_role_is_reported()
    {
        var realm = RealmGrantGraph.ReadRealm();
        var role = realm["roles"]!["realm"]!.AsArray().Single(role => role!["name"]!.GetValue<string>() == "operator")!;
        role["composites"] = new JsonObject { ["client"] = new JsonObject { ["realm-management"] = new JsonArray("manage-users") } };

        Deviations(realm).ShouldContain("operator has operator, realm-management/manage-users, user");
    }

    [Fact]
    public void An_account_nobody_listed_and_an_account_that_is_gone_are_reported()
    {
        var realm = RealmGrantGraph.ReadRealm();
        realm["users"]!.AsArray().Single(user => user!["username"]!.GetValue<string>() == "operator")!["username"] = "stranger";

        Deviations(realm).ShouldContain(deviation => deviation.StartsWith("stranger has", StringComparison.Ordinal));
        Deviations(realm).ShouldContain("operator is missing");
    }

    private static List<string> Deviations(JsonNode realm)
    {
        var held = RealmGrantGraph.RolesByAccount(realm);

        return
        [
            .. held
                .Where(account => !ExpectedRoles.TryGetValue(account.Key, out var expected) || !expected.SequenceEqual(account.Value))
                .Select(account => $"{account.Key} has {string.Join(", ", account.Value)}"),
            .. ExpectedRoles.Keys.Where(account => !held.ContainsKey(account)).Select(account => $"{account} is missing"),
        ];
    }
}
