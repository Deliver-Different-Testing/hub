using Hub.Features.Branding;

namespace Hub.Tests.Features.Branding;

public class BrandColoursTests
{
    [Fact]
    public void Contrast_BlackOnWhite_Is21()
    {
        Assert.Equal(21.0, BrandColours.Contrast("#000000", "#FFFFFF"), 3);
    }

    [Fact]
    public void Contrast_IsSymmetricAndCaseInsensitive()
    {
        Assert.Equal(BrandColours.Contrast("#3bc7f4", "#0D0C2C"), BrandColours.Contrast("#0d0c2c", "#3BC7F4"), 6);
    }

    [Fact]
    public void Contrast_SameColour_Is1()
    {
        Assert.Equal(1.0, BrandColours.Contrast("#13b964", "#13B964"), 6);
    }

    [Fact]
    public void PickHeaderText_LightPrimary_PicksDarkTextLight()
    {
        Assert.Equal("#0D0C2C", BrandColours.PickHeaderText("#3bc7f4", null));
    }

    [Fact]
    public void PickHeaderText_DarkPrimary_PicksWhite()
    {
        Assert.Equal("#FFFFFF", BrandColours.PickHeaderText("#1a237e", null));
    }

    [Fact]
    public void PickHeaderText_UsesTenantTextLightWhenItWins()
    {
        Assert.Equal("#202020", BrandColours.PickHeaderText("#f0f0f0", "#202020"));
    }

    [Fact]
    public void PickHeaderText_NeitherReaches45_FallsBackToBlackOrWhite()
    {
        // Mid grey: white is 4.48:1 and the default dark text 4.2:1, so black (4.68:1) is the best readable choice.
        Assert.Equal("#000000", BrandColours.PickHeaderText("#777777", null));
    }
}
