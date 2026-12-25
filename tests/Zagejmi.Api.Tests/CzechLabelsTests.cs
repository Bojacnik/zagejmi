using System.Globalization;

using Xunit;

using Zagejmi.Api.Localization;

namespace Zagejmi.Api.Tests;

/// <summary>
///     Czech wording of amounts.
/// </summary>
public sealed class CzechLabelsTests
{
    [Theory]
    [InlineData(1, "+1 Goin")]
    [InlineData(3, "+3 Goiny")]
    [InlineData(500, "+500 Goinů")]
    [InlineData(0, "0 Goinů")]
    [InlineData(-2, "-2 Goiny")]
    [InlineData(-120, "-120 Goinů")]
    public void Changes_of_a_balance_carry_their_sign(long amount, string expected)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("cs-CZ");

        Assert.Equal(expected, CzechLabels.SignedGoins(amount));
    }
}
