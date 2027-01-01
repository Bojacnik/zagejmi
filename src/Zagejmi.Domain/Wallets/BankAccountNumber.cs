using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.RegularExpressions;

namespace Zagejmi.Domain.Wallets;

/// <summary>
///     A Czech bank account number (<c>prefix-number/bank code</c>) with valid check digits.
/// </summary>
public sealed partial record BankAccountNumber
{
    // From the last digit to the first; the weighted sum has to be divisible by 11.
    private static readonly int[] Weights = [1, 2, 4, 8, 5, 10, 9, 7, 3, 6];

    private readonly string prefix;
    private readonly string number;
    private readonly string bankCode;

    private BankAccountNumber(string prefix, string number, string bankCode)
    {
        this.prefix = prefix;
        this.number = number;
        this.bankCode = bankCode;
    }

    /// <summary>
    ///     Gets the last four digits of the number, enough for the owner to recognise it.
    /// </summary>
    public string Ending => this.number[^Math.Min(4, this.number.Length)..];

    /// <summary>
    ///     Reads an account number. Spaces and leading zeros do not matter.
    /// </summary>
    /// <param name="text">The text a person typed.</param>
    /// <param name="account">The account number, or <see langword="null" /> when it is not valid.</param>
    /// <returns>Whether it is valid.</returns>
    public static bool TryParse(string? text, [NotNullWhen(true)] out BankAccountNumber? account)
    {
        account = null;
        Match match = Format().Match(string.Concat((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c))));
        if (!match.Success)
        {
            return false;
        }

        string prefix = match.Groups["prefix"].Value.TrimStart('0');
        string number = match.Groups["number"].Value.TrimStart('0');
        if (number.Length < 2 || !HasValidCheckDigit(prefix) || !HasValidCheckDigit(number))
        {
            return false;
        }

        account = new BankAccountNumber(prefix, number, match.Groups["bank"].Value);
        return true;
    }

    /// <summary>
    ///     Writes the number the way banks do.
    /// </summary>
    /// <returns>The account number.</returns>
    public override string ToString() =>
        this.prefix.Length == 0 ? $"{this.number}/{this.bankCode}" : $"{this.prefix}-{this.number}/{this.bankCode}";

    private static bool HasValidCheckDigit(string digits) =>
        digits.Reverse().Select((digit, index) => (digit - '0') * Weights[index]).Sum() % 11 == 0;

    [GeneratedRegex("^((?<prefix>[0-9]{1,6})-)?(?<number>[0-9]{2,10})/(?<bank>[0-9]{4})$", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}
