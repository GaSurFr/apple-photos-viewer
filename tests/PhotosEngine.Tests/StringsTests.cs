using System.Globalization;
using App.Localization;

namespace PhotosEngine.Tests;

public class StringsTests
{
    [Theory]
    [InlineData("fr")]
    [InlineData("fr-FR")]
    [InlineData("fr-CA")]
    public void IsFrench_TrueForAnyFrenchCulture(string cultureName)
    {
        Assert.True(Strings.IsFrench(CultureInfo.GetCultureInfo(cultureName)));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("en-US")]
    [InlineData("en-GB")]
    [InlineData("de")]
    [InlineData("es-ES")]
    public void IsFrench_FalseForNonFrenchCultures(string cultureName)
    {
        Assert.False(Strings.IsFrench(CultureInfo.GetCultureInfo(cultureName)));
    }
}
