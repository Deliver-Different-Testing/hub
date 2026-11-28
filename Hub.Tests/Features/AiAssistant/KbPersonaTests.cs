using System.Security.Claims;
using Hub.Features.AiAssistant;

namespace Hub.Tests.Features.AiAssistant;

public class KbPersonaTests
{
    private static ClaimsPrincipal Signed(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

    [Theory]
    [InlineData("4")]
    [InlineData("1")]
    [InlineData("5")]
    public void TenantStaffAndDfAdmin_AreStaff_WithNoAudienceNarrowing(string clientType)
    {
        var persona = KbPersona.From(Signed(("ClientTypeId", clientType), ("IsCourier", "False"), ("StaffID", "12")));

        Assert.Equal(KbPersonaKind.Staff, persona.Kind);
        Assert.True(persona.IsStaff);
        Assert.Null(persona.Audiences);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("")]
    [InlineData("abc")]
    public void CustomersNetworkPartnersAndUnknownTypes_AreCustomers(string clientType)
    {
        var persona = KbPersona.From(Signed(("ClientTypeId", clientType), ("IsCourier", "False")));

        Assert.Equal(KbPersonaKind.Customer, persona.Kind);
        Assert.Equal(["customer"], persona.Audiences);
    }

    [Fact]
    public void ACourierLogin_IsACourier_WhateverTheClientType()
    {
        var persona = KbPersona.From(Signed(("ClientTypeId", "4"), ("IsCourier", "True")));

        Assert.Equal(KbPersonaKind.Courier, persona.Kind);
        Assert.Equal(["courier", "driver"], persona.Audiences);
    }

    [Fact]
    public void NoPrincipalOrAnonymous_FailsClosedToCustomer()
    {
        Assert.Equal(KbPersonaKind.Customer, KbPersona.From(null).Kind);
        Assert.Equal(KbPersonaKind.Customer, KbPersona.From(new ClaimsPrincipal(new ClaimsIdentity())).Kind);
    }
}
