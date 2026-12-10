using Hub.Interfaces;
using Hub.Models;
using Hub.Models.Master;
using Hub.Repositories;
using NSubstitute;

namespace Hub.Tests.Helpers;

public static class AccountTestData
{
    public sealed record RepositorySet(
        ConnectionStringManager ConnectionStringManager,
        AuthenticationRepository AuthRepo,
        Repository DespatchRepo);

    // Wires real repositories over the in-memory contexts, with the reset-password proc mocked to succeed.
    public static RepositorySet CreateRepositories(
        MasterContext masterCtx,
        DynamicDespatchDbContext despatchCtx,
        Action<IDespatchContextProcedures>? configureProcs = null)
    {
        var mockProcs = Substitute.For<IDespatchContextProcedures>();
        configureProcs?.Invoke(mockProcs);
        mockProcs.NET_stpContact_ResetPasswordAsync(
                Arg.Any<int?>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<OutputParameter<int>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        despatchCtx.Procedures = mockProcs;

        var tenantService = Substitute.For<ITenantService>();
        return new RepositorySet(
            new ConnectionStringManager(),
            new AuthenticationRepository(masterCtx),
            new Repository(despatchCtx, tenantService));
    }
}
