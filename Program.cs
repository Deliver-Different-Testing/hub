using System.Security.AccessControl;
using Hub.Features.AgentAccess;
using System.Threading.RateLimiting;
using Hub.Controllers.Api;
using Hub.Extensions;
using Hub.Features.AgentAccess.Keys;
using Hub.Features.AgentAccess.Oauth;
using Hub.Features.AiAssistant;
using Hub.Features.ChatToken;
using Hub.Services;
using Hub.ViewModels;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.StaticFiles;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddHealthChecks();
builder.Configuration.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);
Log.Logger = new LoggerConfiguration().ReadFrom.Configuration(builder.Configuration).WriteTo.Console().CreateLogger();

builder.Services.AddControllersWithViews()
    .ConfigureApiBehaviorOptions(SpaApiControllerBase.ConfigureInvalidModelState);
builder.Services.AddAntiforgery(o => { o.HeaderName = "X-XSRF-TOKEN"; });
builder.Services.AddHttpClient();

var connectionString = Environment.GetEnvironmentVariable("MasterSQLConnection") ?? string.Empty;
if (string.IsNullOrEmpty(connectionString))
{
    throw new InvalidOperationException(
        "Could not find a connection string named 'MasterSQLConnection'.");
}

var domain = Environment.GetEnvironmentVariable("Domain") ?? string.Empty;
if (string.IsNullOrEmpty(domain) && !builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException(
        "Could not find a env var string named 'Domain'.");
}

var redisConfig = Environment.GetEnvironmentVariable("RedisConfig");
if (string.IsNullOrEmpty(redisConfig))
{
    throw new InvalidOperationException(
        "Could not find a Redis Env Var named 'RedisConfig'.");
}

builder.Services
    .AddDatabaseServices(connectionString)
    .AddAwsServices(builder.Configuration)
    .AddRedisServices(redisConfig)
    .AddAppServices();

builder.Services.AddAiAssistant(builder.Configuration, builder.Environment);
builder.Services.AddChatToken(builder.Configuration);

// Per-tenant OAuth keys live in SSM under AgentAccessSsmPrefix, else /hub/<env>/<tenant>/agent-access for the issuer's
// host, and are created there when missing; neither = ephemeral keys and a closed gate.
var agentAccessSsmPrefix = Environment.GetEnvironmentVariable("AgentAccessSsmPrefix");
// Never derived in Development: a local TenantURL may name a deployed tenant, whose issuer and keys a local Hub must not take on.
var (agentAccessIssuer, agentAccessIssuerSource) = AgentAccessKeyBootstrap.ResolveIssuer(
    Environment.GetEnvironmentVariable("AgentAccessIssuer"),
    builder.Environment.IsDevelopment() ? null : Environment.GetEnvironmentVariable("TenantURL"));
Log.Information("Agent access issuer: {Issuer} (source: {Source})", agentAccessIssuer ?? "unset", agentAccessIssuerSource);
// The OAuth store should use its own least-privilege SQL login (reaches only the McpOAuth tables).
var agentAccessStore = AgentAccessOAuthStore.ResolveConnectionString(
    connectionString, Environment.GetEnvironmentVariable("AgentAccessOAuthSQLConnection"));
if (agentAccessStore.Dedicated)
{
    Log.Information("Agent access: {Description}", agentAccessStore.Description);
}
else
{
    Log.Warning("Agent access: {Description}", agentAccessStore.Description);
}

builder.Services.AddAgentAccessOAuth(
    agentAccessStore.ConnectionString,
    new AgentAccessOAuthSettings(
        agentAccessSsmPrefix,
        agentAccessIssuer,
        AgentAccessKeyBootstrap.ResolvePrefix(agentAccessSsmPrefix, agentAccessIssuer) is null
            ? null
            : AwsServiceExtensions.CreateAgentAccessKeySource(
                builder.Configuration, Environment.GetEnvironmentVariable("AgentAccessKmsKeyId")),
        Clients: builder.Configuration.GetSection("AgentAccess:Clients").Get<List<AgentAccessClientOptions>>() ?? [],
        McpResource: Environment.GetEnvironmentVariable("AgentAccessMcpResource"),
        ClientMetadataHosts: builder.Configuration.GetSection("AgentAccess:ClientMetadata:AllowedHosts").Get<string[]>(),
        McpClientSecret: Environment.GetEnvironmentVariable("AgentAccessMcpClientSecret"),
        ClusterIssuer: builder.Configuration["AgentAccess:ClusterIssuer"],
        McpServiceAccounts: builder.Configuration.GetSection("AgentAccess:McpServiceAccounts").Get<string[]>(),
        AdminServiceAccounts: builder.Configuration.GetSection("AgentAccess:AdminServiceAccounts").Get<string[]>(),
        CapabilityServiceAccounts: builder.Configuration.GetSection("AgentAccess:CapabilityServiceAccounts").Get<string[]>()));

if (builder.Environment.IsDevelopment())
{
    var keyDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeliverDifferent", "DataProtection-Keys");

    // Ensure directory exists with proper permissions
    if (!Directory.Exists(keyDirectory))
    {
        var dirInfo = Directory.CreateDirectory(keyDirectory);

        if (OperatingSystem.IsWindows())
        {
            // Get current user's identity
            var currentUser = System.Security.Principal.WindowsIdentity.GetCurrent();
            const FileSystemRights fileSystemRights = FileSystemRights.FullControl;
            const InheritanceFlags inheritanceFlags = InheritanceFlags.ContainerInherit |
                                                      InheritanceFlags.ObjectInherit;
            const PropagationFlags propagationFlags = PropagationFlags.None;
            const AccessControlType accessControlType = AccessControlType.Allow;

            var accessRule = new FileSystemAccessRule(
                currentUser.Name,
                fileSystemRights,
                inheritanceFlags,
                propagationFlags,
                accessControlType);

            var security = dirInfo.GetAccessControl();
            security.AddAccessRule(accessRule);
            dirInfo.SetAccessControl(security);
        }
    }

    if (OperatingSystem.IsWindows())
    {
        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory))
            .SetApplicationName("DeliverDifferent")
            .ProtectKeysWithDpapi();
    }

    Log.Information("DataProtection configured to use directory: {KeyDirectory}", keyDirectory);
}
else
{
    builder.Services.AddDataProtection().PersistKeysToAWSSystemsManager("/Hub/DataProtection")
        .SetApplicationName("DeliverDifferent");
}

builder.Services.AddAuthentication("Identity.Application")
    .AddCookie("Identity.Application", options =>
    {
        options.Cookie.Name = ".AspNet.SharedCookie";
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;
        options.AccessDeniedPath = "/Forbidden/";
        options.LoginPath = "/Account/Login";
        options.Cookie.HttpOnly = true;
        options.Cookie.Domain = domain;

        // Re-read a signed-in staff member's branch scope now and then, so a change an admin makes reaches people who are
        // already signed in (and cookies issued before the claim existed). Never throws and never widens on failure.
        options.Events.OnValidatePrincipal = BranchClaimCookie.ValidateAsync;

        // The SPA calls /api/* with fetch, which cannot follow a login redirect: answer 401/403 there
        // and keep the redirect for everything else (the /connect/authorize flow still relies on it).
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return context.Response.WriteAsJsonAsync(new { error = "Not signed in." });
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return context.Response.WriteAsJsonAsync(new { error = "You don't have access to this." });
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
    });

builder.Services.AddSession(options =>
{
    options.Cookie.Name = "hub_session";
    options.IdleTimeout = TimeSpan.FromMinutes(60 * 24);
});

// Rate limiting.
//
// Eight [EnableRateLimiting] attributes were already on controllers across this application, naming
// "api" and "auth" - and none of them did anything, because the limiter was never registered. This
// registers it, which means those attributes start being honoured the moment a policy of that name
// exists.
//
// So "api" and "auth" are defined here as deliberate no-ops. Turning on real limits for sign-in,
// admin users, the partner directory and tenant branding all at once is a live behaviour change
// across endpoints that have never been limited, and it is not this change's to make - it needs
// numbers somebody has chosen. Naming them keeps the attributes from throwing "No policy found"
// while leaving exactly one seam to fill in when those numbers exist.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("api", _ => RateLimitPartition.GetNoLimiter("all"));
    options.AddPolicy("auth", _ => RateLimitPartition.GetNoLimiter("all"));
    AssistantRateLimiting.Add(options);

    // Merchant sign-in answers a guess at a password, which is a far softer target than an
    // eighty-bit pairing code. This limit is load-bearing rather than belt-and-braces.
    //
    // Partitioned by shop, and that is the point: every request arrives from the front door's egress
    // The one real policy here was Shopify merchant sign-in, partitioned by shop with a global cap
    // behind it across every shop at once. Both went with the endpoints: the front door checks a
    // merchant's password against master itself now, and rate-limits it there - see
    // RateLimitPolicies.SignIn in dfrnt-shopify-app, which is the limiter that matters, because it
    // is the one in front of the PBKDF2 verification.
    //
    // With /api/shopify gone the GlobalLimiter had nothing left to bound - every other path
    // resolved to NoLimiter - so it went too rather than staying as a no-op wrapped around every
    // request in the application.
});

var app = builder.Build();
app.UseIngressForwardedHeaders();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/healthz");
app.MapGet("/diagnostics", async (AuthDiagnostics diagnostics) =>
    await diagnostics.RunDiagnosticsAsync());

// Configure the HTTP request pipeline.
var provider = new FileExtensionContentTypeProvider { Mappings = { [".tpl"] = "text/plain" } };

var noCacheFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "index.html", "sw.js", "manifest.webmanifest", "registerSW.js"
};
var staticFileOptions = new StaticFileOptions
{
    ContentTypeProvider = provider,
    OnPrepareResponse = x =>
    {
        var path = x.Context.Request.Path.Value ?? string.Empty;
        if (noCacheFiles.Contains(x.File.Name))
        {
            x.Context.Response.Headers.Append("Cache-Control", "no-cache");
        }
        else if (path.StartsWith("/static/"))
        {
            x.Context.Response.Headers.Append("Cache-Control", "public, max-age=31536000, immutable");
        }
        else if (path.StartsWith("/images/"))
        {
            x.Context.Response.Headers.Append("Cache-Control", "public, max-age=86400");
        }
        else
        {
            x.Context.Response.Headers.Append("Cache-Control", "no-cache, no-store");
            x.Context.Response.Headers.Append("Pragma", "no-cache");
            x.Context.Response.Headers.Append("Expires", "0");
        }
    }
};

// Frame/cache headers for the SPA's AI-app connect pages; must wrap the index.html the fallback serves.
app.UseAgentAccessPageHeaders();
app.UseStaticFiles(staticFileOptions);

app.UseSession();
app.UseCookiePolicy();
app.UseRouting();
app.UseAgentAccessEndpointGate();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

// An unknown API path is a 404, never the SPA shell. The literal prefix outranks the catch-all below.
app.MapFallback("/api/{**path}", () => Results.NotFound(new ApiError("Not found.")));

// Every other path that is not a file belongs to the React router, including the AI-app connect pages under
// /agent-access. MVC routes (Account/CreditCard, Account/AcceptTenantSwitchToken, /connect/authorize) and the
// middleware endpoints match first.
app.MapFallbackToFile("{*path:nonfile}", "index.html", staticFileOptions);

app.Run();
return;

public partial class Program;
