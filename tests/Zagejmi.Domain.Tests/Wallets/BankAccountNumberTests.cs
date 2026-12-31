using Xunit;

using Zagejmi.Domain.Wallets;

namespace Zagejmi.Domain.Tests.Wallets;

public sealed class BankAccountNumberTests
{
    [Theory]
    [InlineData("19-2000145399/0800", "19-2000145399/0800")]
    [InlineData(" 19-2000145399/0800 ", "19-2000145399/0800")]
    [InlineData("19 - 2000145399 / 0800", "19-2000145399/0800")]
    [InlineData("2000145399/0800", "2000145399/0800")]
    [InlineData("000000-2000145399/0800", "2000145399/0800")]
    [InlineData("000019-2000145399/0800", "19-2000145399/0800")]
    public void Valid_numbers_are_read_and_written_in_one_form(string text, string expected)
    {
        Assert.True(BankAccountNumber.TryParse(text, out BankAccountNumber? number));
        Assert.Equal(expected, number.ToString());
        Assert.Equal("5399", number.Ending);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2000145399")]
    [InlineData("2000145398/0800")]
    [InlineData("18-2000145399/0800")]
    [InlineData("2000145399/080")]
    [InlineData("0/0800")]
    [InlineData("0000000000/0800")]
    [InlineData("12000145399/0800")]
    [InlineData("1-2-2000145399/0800")]
    [InlineData("CZ6508000000192000145399")]
    [InlineData("٢٠٠٠١٤٥٣٩٩/0800")]
    public void Anything_else_is_refused(string? text)
    {
        Assert.False(BankAccountNumber.TryParse(text, out BankAccountNumber? number));
        Assert.Null(number);
    }
}
