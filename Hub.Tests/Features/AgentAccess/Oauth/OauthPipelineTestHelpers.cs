using Hub.Extensions;
using Hub.Features.AgentAccess;
using Hub.Features.AgentAccess.Gate;
using Hub.Features.AgentAccess.Keys;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using OpenIddict.Abstractions;

namespace Hub.Tests.Features.AgentAccess.Oauth;

internal static class OauthPipelineTestHelpers
{
    public static async Task<WebApplication> StartAsync(
        AgentAccessReason reason, AgentAccessOAuthSettings? settings = null, bool tenantKnown = true, bool behindIngress = false)
    {
        var gate = Substitute.For<IAgentAccessGate>();
        gate.EvaluateAsync(Arg.Any<CancellationToken>())
            .Returns(new AgentAccessDecision(reason == AgentAccessReason.Enabled, reason));
        var tenants = Substitute.For<IAgentAccessTenantResolver>();
        tenants.ResolveAsync(Arg.Any<CancellationToken>())
            .Returns(tenantKnown ? new AgentAccessTenant(12, "urgent", "Urgent Couriers") : null);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(gate);
        builder.Services.AddSingleton(tenants);
        builder.Services.AddAuthentication("Cookies").AddCookie("Cookies");
        builder.Services.AddAuthorization();
        builder.Services.AddAgentAccessOAuth("Server=unused;Database=unused;", settings);

        var app = builder.Build();
        if (behindIngress) app.UseIngressForwardedHeaders(builder.Configuration);
        app.UseRouting();
        app.UseAgentAccessEndpointGate();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/ping", () => "pong");

        await app.StartAsync();
        return app;
    }

    public static async Task RevokeAllAuthorizationsAsync(WebApplication app, CancellationToken ct)
    {
        using var scope = app.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        await foreach (var authorization in manager.ListAsync(null, null, ct)) await manager.TryRevokeAsync(authorization, ct);
    }
}
