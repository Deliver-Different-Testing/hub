using Hub.Features.AgentAccess.Capabilities;
using Hub.Interfaces;

namespace Hub.Tests.Features.AgentAccess.Capabilities;

// Tool verbs: granted only when the verb, the hub tile and every role-action key the tool lists all pass (level 1 or
// more; no explicit row on the key or an ancestor falls back to the tile decision; explicit None denies). dw-* menu
// screens are deliberately not checked (Jacob, 2026-11-12).
public partial class AgentCapabilityResolverTests
{
    private static readonly string[] JobSearchTools =
        ["agent-tool-job-search", "agent-tool-job-story", "agent-tool-job-evidence"];

    private static string[] ToolVerbs => AgentToolCatalogue.Tools.Select(t => t.Verb).ToArray();

    private const string DriverAppConfig = "agent-tool-driver-app-config";

    // The tools a tenant admin role can be granted; the RequiresDfAdmin ones are never available to them.
    private static string[] OpenToolVerbs => AgentToolCatalogue.Tools.Where(t => !t.RequiresDfAdmin).Select(t => t.Verb).ToArray();

    private static string[] VerbsOn(string tile) =>
        AgentToolCatalogue.Tools.Where(t => t.HubTile == tile && !t.RequiresDfAdmin).Select(t => t.Verb).ToArray();

    private static void GrantTools(DynamicDespatchDbContext ctx, int roleId)
    {
        DenyAllVerbs(ctx, roleId);
        Set(ctx, roleId, AgentCapabilities.Connect, 1);
        foreach (var verb in ToolVerbs) Set(ctx, roleId, verb, 1);
    }

    [Fact]
    public async Task Tools_with_no_screen_rows_follow_the_despatch_tile()
    {
        await using var ctx = NewContext(nameof(Tools_with_no_screen_rows_follow_the_despatch_tile));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.Equal(OpenToolVerbs.Append(AgentCapabilities.Connect).Order(), result.Capabilities.Order());
        Assert.All(result.Tools.Where(t => t.Key != DriverAppConfig).Select(t => t.Value), t => Assert.Equal(new AgentToolDecision(true, true, null), t));
    }

    [Fact]
    public async Task A_tile_the_tenant_does_not_have_blocks_the_tools_with_a_reason()
    {
        await using var ctx = NewContext(nameof(A_tile_the_tenant_does_not_have_blocks_the_tools_with_a_reason));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx, enabledTiles: [IntegrationManager, Configurator]);

        Assert.Equal(VerbsOn(AgentToolCatalogue.ConfiguratorTile).Append(AgentCapabilities.Connect).Append(KnowledgeBase).Order(), result.Capabilities.Order());
        Assert.All(
            AgentToolCatalogue.Tools.Where(t => t.HubTile == AgentToolCatalogue.DespatchTile),
            t => Assert.Equal(new AgentToolDecision(true, false, "Despatch Web tile is off"), result.Tools[t.Verb]));
    }

    [Fact]
    public async Task An_explicit_none_on_the_despatch_tile_denies_every_tool()
    {
        await using var ctx = NewContext(nameof(An_explicit_none_on_the_despatch_tile_denies_every_tool));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, IntegrationManager, 1);
        Set(ctx, RoleA, DespatchWeb, 0);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.Equal([AgentCapabilities.Connect, KnowledgeBase], result.Capabilities.Order());
        Assert.All(result.Tools.Where(t => t.Key != KnowledgeBase).Select(t => t.Value), t => Assert.False(t.Screen));
    }

    private const string KnowledgeBase = "agent-tool-knowledge-base";

    [Fact]
    public async Task A_tool_with_no_tile_is_granted_on_its_verb_alone_with_no_tiles_at_all()
    {
        await using var ctx = NewContext(nameof(A_tool_with_no_tile_is_granted_on_its_verb_alone_with_no_tiles_at_all));
        Seed(ctx, roles: [RoleA]);
        DenyAllVerbs(ctx, RoleA);
        Set(ctx, RoleA, AgentCapabilities.Connect, 1);
        Set(ctx, RoleA, KnowledgeBase, 1);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx, enabledTiles: []);

        Assert.Equal([AgentCapabilities.Connect, KnowledgeBase], result.Capabilities.Order());
        Assert.Equal(new AgentToolDecision(true, true, null), result.Tools[KnowledgeBase]);
    }

    [Fact]
    public async Task A_tool_with_no_tile_is_denied_with_the_verb_reason_when_its_verb_is_off()
    {
        await using var ctx = NewContext(nameof(A_tool_with_no_tile_is_denied_with_the_verb_reason_when_its_verb_is_off));
        Seed(ctx, roles: [RoleA]);
        DenyAllVerbs(ctx, RoleA);
        Set(ctx, RoleA, AgentCapabilities.Connect, 1);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx, enabledTiles: []);

        Assert.Equal([AgentCapabilities.Connect], result.Capabilities);
        Assert.Equal(new AgentToolDecision(false, true, "agent-tool-knowledge-base is off for this role"), result.Tools[KnowledgeBase]);
    }

    [Fact]
    public async Task A_configured_role_holding_the_tile_with_no_screen_rows_keeps_the_tools()
    {
        await using var ctx = NewContext(nameof(A_configured_role_holding_the_tile_with_no_screen_rows_keeps_the_tools));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, IntegrationManager, 1);
        Set(ctx, RoleA, DespatchWeb, 1);
        Set(ctx, RoleA, Configurator, 0);
        await ctx.SaveChangesAsync(Ct);

        Assert.Equal(VerbsOn(AgentToolCatalogue.DespatchTile).Append(AgentCapabilities.Connect).Append(KnowledgeBase).Order(), (await Resolve(ctx)).Order());
    }

    [Fact]
    public async Task An_explicit_none_on_a_dw_menu_key_no_longer_blocks_any_tool()
    {
        await using var ctx = NewContext(nameof(An_explicit_none_on_a_dw_menu_key_no_longer_blocks_any_tool));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, "dw-job-search", 0);
        Set(ctx, RoleA, "dw-recurring-jobs", 0);
        Set(ctx, RoleA, "dw-driver-management", 0);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        foreach (var verb in JobSearchTools) Assert.Contains(verb, result.Capabilities);
        Assert.Contains("agent-tool-recurring-check", result.Capabilities);
        Assert.Contains("agent-tool-driver-day", result.Capabilities);
        Assert.All(result.Tools.Where(t => t.Key != DriverAppConfig).Select(t => t.Value), t => Assert.Equal(new AgentToolDecision(true, true, null), t));
    }

    [Fact]
    public async Task A_tool_verb_that_is_off_is_not_granted_even_when_the_tile_is_on()
    {
        await using var ctx = NewContext(nameof(A_tool_verb_that_is_off_is_not_granted_even_when_the_tile_is_on));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, "agent-tool-job-story", 0);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.DoesNotContain("agent-tool-job-story", result.Capabilities);
        Assert.Equal(new AgentToolDecision(false, true, "agent-tool-job-story is off for this role"), result.Tools["agent-tool-job-story"]);
    }

    [Theory]
    [InlineData("agent-tool-automation-census", "cfg-automations")]
    [InlineData("agent-tool-fleet-compliance", "cfg-fleet")]
    [InlineData("agent-tool-fleet-compliance", "courier-compliance-monitoring")]
    [InlineData("agent-tool-run-report", "reports")]
    public async Task A_configurator_tool_is_granted_when_the_verb_the_tile_and_every_screen_key_are_granted(string verb, string _)
    {
        await using var ctx = NewContext($"{nameof(A_configurator_tool_is_granted_when_the_verb_the_tile_and_every_screen_key_are_granted)}-{verb}-{_}");
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, IntegrationManager, 1);
        Set(ctx, RoleA, DespatchWeb, 1);
        Set(ctx, RoleA, Configurator, 1);
        foreach (var key in AgentToolCatalogue.Tools.Single(t => t.Verb == verb).ScreenKeys) Set(ctx, RoleA, key, 1);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.Contains(verb, result.Capabilities);
        Assert.Equal(new AgentToolDecision(true, true, null), result.Tools[verb]);
    }

    [Theory]
    [InlineData("agent-tool-automation-census")]
    [InlineData("agent-tool-fleet-compliance")]
    [InlineData("agent-tool-run-report")]
    public async Task A_configurator_tool_is_denied_when_the_configurator_tile_is_denied(string verb)
    {
        await using var ctx = NewContext($"{nameof(A_configurator_tool_is_denied_when_the_configurator_tile_is_denied)}-{verb}");
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, IntegrationManager, 1);
        Set(ctx, RoleA, DespatchWeb, 1);
        Set(ctx, RoleA, Configurator, 0);
        foreach (var key in AgentToolCatalogue.Tools.Single(t => t.Verb == verb).ScreenKeys) Set(ctx, RoleA, key, 1);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.DoesNotContain(verb, result.Capabilities);
        Assert.Equal(new AgentToolDecision(true, false, "Configurator tile is off"), result.Tools[verb]);
        Assert.Contains("agent-tool-job-search", result.Capabilities);
    }

    [Theory]
    [InlineData("agent-tool-automation-census", "cfg-automations")]
    [InlineData("agent-tool-fleet-compliance", "cfg-fleet")]
    [InlineData("agent-tool-fleet-compliance", "courier-compliance-monitoring")]
    [InlineData("agent-tool-run-report", "reports")]
    public async Task A_configurator_tool_is_denied_naming_the_key_when_a_screen_key_is_none(string verb, string blocked)
    {
        await using var ctx = NewContext($"{nameof(A_configurator_tool_is_denied_naming_the_key_when_a_screen_key_is_none)}-{verb}-{blocked}");
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        foreach (var key in AgentToolCatalogue.Tools.Single(t => t.Verb == verb).ScreenKeys) Set(ctx, RoleA, key, 1);
        Set(ctx, RoleA, blocked, 0);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.DoesNotContain(verb, result.Capabilities);
        Assert.Equal(new AgentToolDecision(true, false, $"{blocked} is off for this role"), result.Tools[verb]);
    }

    [Theory]
    [InlineData("agent-tool-automation-census")]
    [InlineData("agent-tool-fleet-compliance")]
    [InlineData("agent-tool-run-report")]
    public async Task A_configurator_tool_with_no_row_on_its_screen_keys_follows_the_tile_decision(string verb)
    {
        await using var ctx = NewContext($"{nameof(A_configurator_tool_with_no_row_on_its_screen_keys_follows_the_tile_decision)}-{verb}");
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        await ctx.SaveChangesAsync(Ct);

        var granted = await ResolveDetailed(ctx);
        Assert.Contains(verb, granted.Capabilities);
        Assert.Equal(new AgentToolDecision(true, true, null), granted.Tools[verb]);

        Set(ctx, RoleA, IntegrationManager, 1);
        Set(ctx, RoleA, DespatchWeb, 1);
        Set(ctx, RoleA, Configurator, 0);
        await ctx.SaveChangesAsync(Ct);

        var denied = await ResolveDetailed(ctx);
        Assert.DoesNotContain(verb, denied.Capabilities);
        Assert.Equal(new AgentToolDecision(true, false, "Configurator tile is off"), denied.Tools[verb]);
    }

    [Fact]
    public async Task A_per_client_override_on_the_tool_verb_beats_the_global_row()
    {
        await using var ctx = NewContext(nameof(A_per_client_override_on_the_tool_verb_beats_the_global_row));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, "agent-tool-driver-day", 0, clientId: ClientId);
        await ctx.SaveChangesAsync(Ct);

        var result = await Resolve(ctx);

        Assert.DoesNotContain("agent-tool-driver-day", result);
        Assert.Contains("agent-tool-job-search", result);
    }

    [Fact]
    public async Task The_dispatch_board_needs_view_dispatch_board()
    {
        await using var ctx = NewContext(nameof(The_dispatch_board_needs_view_dispatch_board));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, "view-dispatch-board", 0);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);
        Assert.DoesNotContain("agent-tool-dispatch-board", result.Capabilities);
        Assert.Equal(
            new AgentToolDecision(true, false, "view-dispatch-board is off for this role"),
            result.Tools["agent-tool-dispatch-board"]);

        Set(ctx, RoleA, "view-dispatch-board", 1);
        await ctx.SaveChangesAsync(Ct);
        Assert.Contains("agent-tool-dispatch-board", await Resolve(ctx));
    }

    [Fact]
    public async Task A_per_client_override_on_view_dispatch_board_beats_the_global_none()
    {
        await using var ctx = NewContext(nameof(A_per_client_override_on_view_dispatch_board_beats_the_global_none));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, "view-dispatch-board", 0);
        Set(ctx, RoleA, "view-dispatch-board", 1, clientId: ClientId);
        await ctx.SaveChangesAsync(Ct);

        Assert.Contains("agent-tool-dispatch-board", await Resolve(ctx));
    }

    [Fact]
    public async Task Stacked_roles_union_view_dispatch_board()
    {
        await using var ctx = NewContext(nameof(Stacked_roles_union_view_dispatch_board));
        Seed(ctx, roles: [RoleA, RoleB]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, "view-dispatch-board", 0);
        Set(ctx, RoleB, "view-dispatch-board", 1);
        await ctx.SaveChangesAsync(Ct);

        Assert.Contains("agent-tool-dispatch-board", await Resolve(ctx));
    }

    [Fact]
    public async Task Data_classes_and_connection_management_are_independent_of_the_tools()
    {
        await using var ctx = NewContext(nameof(Data_classes_and_connection_management_are_independent_of_the_tools));
        Seed(ctx, roles: [RoleA]);
        DenyAllVerbs(ctx, RoleA);
        Set(ctx, RoleA, AgentCapabilities.Connect, 1);
        Set(ctx, RoleA, AgentCapabilities.SeeCosts, 1);
        Set(ctx, RoleA, AgentCapabilities.SeePod, 1);
        Set(ctx, RoleA, AgentCapabilities.ManageConnections, 1);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.Equal(
            new[] { AgentCapabilities.Connect, AgentCapabilities.SeeCosts, AgentCapabilities.SeePod, AgentCapabilities.ManageConnections }.Order(),
            result.Capabilities.Order());
        Assert.All(result.Tools.Values, t => Assert.False(t.Verb));
    }

    [Fact]
    public async Task Tools_are_not_granted_without_connect_but_still_report_their_decision()
    {
        await using var ctx = NewContext(nameof(Tools_are_not_granted_without_connect_but_still_report_their_decision));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, AgentCapabilities.Connect, 0);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.Empty(result.Capabilities);
        Assert.Equal(ToolVerbs.Length, result.Tools.Count);
    }

    [Fact]
    public async Task DF_admin_passes_every_tool()
    {
        await using var ctx = NewContext(nameof(DF_admin_passes_every_tool));
        Seed(ctx, roles: [RoleA], clientTypeId: 5);
        DenyAllVerbs(ctx, RoleA);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx, enabledTiles: []);

        Assert.Equal(ToolVerbs.Order(), result.Tools.Keys.Order());
        Assert.All(result.Tools.Values, t => Assert.Equal(new AgentToolDecision(true, true, null), t));
        Assert.Contains(AgentCapabilities.ManageConnections, result.Capabilities);
    }

    [Fact]
    public async Task A_tenant_admin_role_holding_the_verb_and_tile_is_denied_a_DF_admin_only_tool()
    {
        await using var ctx = NewContext(nameof(A_tenant_admin_role_holding_the_verb_and_tile_is_denied_a_DF_admin_only_tool));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        Set(ctx, RoleA, DespatchWeb, 1);
        Set(ctx, RoleA, Configurator, 1);
        Set(ctx, RoleA, "cfg-df-drive-config", 1);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.DoesNotContain(DriverAppConfig, result.Capabilities);
        Assert.Equal(new AgentToolDecision(false, false, "df_admin_required"), result.Tools[DriverAppConfig]);
    }

    [Fact]
    public async Task A_DF_admin_only_tool_does_not_affect_the_other_tools_for_a_tenant_admin()
    {
        await using var ctx = NewContext(nameof(A_DF_admin_only_tool_does_not_affect_the_other_tools_for_a_tenant_admin));
        Seed(ctx, roles: [RoleA]);
        GrantTools(ctx, RoleA);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx);

        Assert.Equal(OpenToolVerbs.Append(AgentCapabilities.Connect).Order(), result.Capabilities.Order());
        Assert.Contains("agent-tool-notification-for-event", result.Capabilities);
        Assert.Contains("agent-tool-price-upload-plan", result.Capabilities);
        Assert.Contains("agent-tool-job-search", result.Capabilities);
    }

    [Fact]
    public async Task DF_admin_gets_the_DF_admin_only_tool()
    {
        await using var ctx = NewContext(nameof(DF_admin_gets_the_DF_admin_only_tool));
        Seed(ctx, roles: [RoleA], clientTypeId: 5);
        DenyAllVerbs(ctx, RoleA);
        await ctx.SaveChangesAsync(Ct);

        var result = await ResolveDetailed(ctx, enabledTiles: []);

        Assert.Contains(DriverAppConfig, result.Capabilities);
        Assert.Equal(new AgentToolDecision(true, true, null), result.Tools[DriverAppConfig]);
    }
}
