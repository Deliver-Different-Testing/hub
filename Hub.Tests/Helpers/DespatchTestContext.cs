using Hub.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;

namespace Hub.Tests.Helpers;

public static class DespatchTestContext
{
    private const string Stub = "test";

    // The connection-string manager is never consulted: OnConfiguring short-circuits when the options are already configured.
    public static DynamicDespatchDbContext NewDynamicContext(string name)
    {
        var options = new DbContextOptionsBuilder<DespatchContext>()
            .UseInMemoryDatabase(name)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new DynamicDespatchDbContext(options, Substitute.For<IConnectionStringManager>());
    }

    public static void AddContactWithRoles(
        DynamicDespatchDbContext ctx, int contactId, int clientId, int[] knownRoleIds, int[] stackedRoleIds,
        int[]? inactiveRoleIds, int? legacyRoleId)
    {
        foreach (var roleId in knownRoleIds)
        {
            ctx.TblContactRoles.Add(new TblContactRole { ContactRoleId = roleId, IsActive = !(inactiveRoleIds ?? []).Contains(roleId) });
        }

        foreach (var roleId in stackedRoleIds)
        {
            ctx.TblContactContactRoles.Add(new TblContactContactRole { ClientContactId = contactId, ContactRoleId = roleId });
        }

        ctx.TucClientContacts.Add(new TucClientContact
        {
            UcctId = contactId,
            UcctClientId = clientId,
            ContactRoleId = legacyRoleId,
            CreatedBy = Stub, LastModifiedBy = Stub
        });
    }
}
