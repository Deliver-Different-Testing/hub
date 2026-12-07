using Microsoft.EntityFrameworkCore;

namespace Hub.Services;

public static class ContactRoleLookup
{
    // Stacked roles (tblContactContactRole) first, else the contact's single primary
    // ContactRoleId; inactive roles count for nothing. Mirrors the configurator's
    // RolePermissionResolver - if the two ever disagree, the configurator wins.
    public static async Task<List<int>> LoadRoleIdsAsync(
        this DynamicDespatchDbContext context, int contactId, CancellationToken cancellationToken = default)
    {
        var stacked = await context.TblContactContactRoles.AsNoTracking()
            .Where(j => j.ClientContactId == contactId)
            .Join(context.TblContactRoles.AsNoTracking().Where(r => r.IsActive),
                j => j.ContactRoleId, r => r.ContactRoleId, (j, r) => r.ContactRoleId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (stacked.Count > 0) return stacked;

        var single = await context.TucClientContacts.AsNoTracking()
            .Where(c => c.UcctId == contactId)
            .Select(c => c.ContactRoleId)
            .FirstOrDefaultAsync(cancellationToken);
        if (single is not ({ } roleId and > 0)) return [];

        return await context.TblContactRoles.AsNoTracking().AnyAsync(r => r.ContactRoleId == roleId && r.IsActive, cancellationToken)
            ? [roleId]
            : [];
    }
}
