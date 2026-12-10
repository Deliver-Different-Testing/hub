using Hub.Models;
using Hub.Services;
using Hub.Tests.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Hub.Tests.Services;

public class ContactRoleLookupTests
{
    private const int ContactId = 100;

    [Fact]
    public async Task Stacked_active_roles_win_over_the_primary_role()
    {
        await using var ctx = NewContext(nameof(Stacked_active_roles_win_over_the_primary_role));
        ctx.TblContactRoles.AddRange(Role(1, true), Role(2, true), Role(3, false), Role(9, true));
        ctx.TblContactContactRoles.AddRange(Stack(1), Stack(2), Stack(3));
        ctx.TucClientContacts.Add(new TucClientContact { UcctId = ContactId, ContactRoleId = 9, CreatedBy = "t", LastModifiedBy = "t" });
        await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);

        var ids = await ctx.LoadRoleIdsAsync(ContactId, TestContext.Current.CancellationToken);

        Assert.Equal([1, 2], ids.Order());
    }

    [Fact]
    public async Task Falls_back_to_the_primary_role_when_nothing_is_stacked()
    {
        await using var ctx = NewContext(nameof(Falls_back_to_the_primary_role_when_nothing_is_stacked));
        ctx.TblContactRoles.Add(Role(9, true));
        ctx.TucClientContacts.Add(new TucClientContact { UcctId = ContactId, ContactRoleId = 9, CreatedBy = "t", LastModifiedBy = "t" });
        await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal([9], await ctx.LoadRoleIdsAsync(ContactId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_inactive_primary_role_counts_for_nothing()
    {
        await using var ctx = NewContext(nameof(An_inactive_primary_role_counts_for_nothing));
        ctx.TblContactRoles.Add(Role(9, false));
        ctx.TucClientContacts.Add(new TucClientContact { UcctId = ContactId, ContactRoleId = 9, CreatedBy = "t", LastModifiedBy = "t" });
        await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Empty(await ctx.LoadRoleIdsAsync(ContactId, TestContext.Current.CancellationToken));
    }

    private static TblContactRole Role(int id, bool active) => new() { ContactRoleId = id, IsActive = active };

    private static TblContactContactRole Stack(int roleId) => new() { ClientContactId = ContactId, ContactRoleId = roleId };

    private static DynamicDespatchDbContext NewContext(string name) => DespatchTestContext.NewDynamicContext(name);
}
