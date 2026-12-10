using Hub.Models;
using Hub.Services;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Hub.Tests.Helpers;

public static class FeatureResolverTestData
{
    public static void AddFeature(
        DynamicDespatchDbContext ctx, string key, int clientTypeId,
        bool clientVisible = true, string status = "Live")
    {
        ctx.Features.Add(new Feature
        {
            FeatureKey = key,
            DisplayName = key,
            Description = "test",
            Category = "HubTile",
            ClientVisible = clientVisible,
            ReleaseStatus = status
        });

        ctx.ClientTypeFeatures.Add(new ClientTypeFeature
        {
            ClientTypeId = clientTypeId,
            FeatureKey = key,
            Visible = true
        });
    }

    public static DynamicDespatchDbContext NewContext(string name)
    {
        var options = new DbContextOptionsBuilder<DespatchContext>()
            .UseInMemoryDatabase(name)
            .Options;

        // Never consulted: OnConfiguring short-circuits when options are already set.
        return new DynamicDespatchDbContext(options, Substitute.For<IConnectionStringManager>());
    }
}
