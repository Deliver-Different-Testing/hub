using Hub.Features.AgentAccess.Oauth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;

namespace Hub.Tests.Features.AgentAccess;

// Restores the shared PartnerDirectoryApiKey env var after a test that sets it.
public abstract class PartnerApiKeyTestBase : IDisposable
{
    private readonly string? _original = Environment.GetEnvironmentVariable("PartnerDirectoryApiKey");

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PartnerDirectoryApiKey", _original);
        GC.SuppressFinalize(this);
    }
}

internal static class AgentAccessTestHelpers
{
    public static ServiceProvider BuildOpenIddictProvider(Action<DbContextOptionsBuilder>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var name = Guid.NewGuid().ToString("N");
        services.AddDbContext<AgentAccessOpenIddictDbContext>(o =>
        {
            o.UseInMemoryDatabase(name);
            o.UseOpenIddict<Guid>();
            configure?.Invoke(o);
        });
        services.AddOpenIddict().AddCore(c => c.UseEntityFrameworkCore().UseDbContext<AgentAccessOpenIddictDbContext>().ReplaceDefaultEntities<Guid>());
        return services.BuildServiceProvider();
    }

    public static async Task<string> CreateGrantAsync(IServiceScope scope, OpenIddictAuthorizationDescriptor descriptor, int tenantId, CancellationToken ct)
    {
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var grant = await manager.CreateAsync(descriptor, ct);
        var id = (await manager.GetIdAsync(grant, ct))!;

        // The in-memory store has no computed columns; SQL Server fills TenantId from Properties.tenant_id.
        var ctx = scope.ServiceProvider.GetRequiredService<AgentAccessOpenIddictDbContext>();
        var row = await ctx.Set<OpenIddictEntityFrameworkCoreAuthorization<Guid>>().FindAsync([Guid.Parse(id)], ct);
        ctx.Entry(row!).Property<int?>("TenantId").CurrentValue = tenantId;
        await ctx.SaveChangesAsync(ct);
        return id;
    }

    public static async Task<string?> GrantStatusAsync(IServiceProvider provider, string id, CancellationToken ct)
    {
        using var scope = provider.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AgentAccessOpenIddictDbContext>();
        return (await ctx.Set<OpenIddictEntityFrameworkCoreAuthorization<Guid>>().FindAsync([Guid.Parse(id)], ct))!.Status;
    }
}
