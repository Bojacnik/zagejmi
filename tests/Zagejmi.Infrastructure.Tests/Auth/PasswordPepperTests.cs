using System;
using System.Collections.Generic;

using Microsoft.Extensions.Configuration;

using Xunit;

using Zagejmi.Infrastructure.Auth.Passwords;

namespace Zagejmi.Infrastructure.Tests.Auth;

public sealed class PasswordPepperTests
{
    private const string Placeholder = "REPLACE_ME_WITH_A_RANDOM_STRING_OF_AT_LEAST_32_CHARACTERS";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(Placeholder)]
    public void Production_fails_fast_without_a_real_pepper(string? pepper)
    {
        Assert.Throws<InvalidOperationException>(() => PasswordPepper.Read(Config(pepper), isProduction: true));
    }

    [Fact]
    public void Production_accepts_a_real_pepper()
    {
        Assert.Equal("a1b2c3", PasswordPepper.Read(Config("a1b2c3"), isProduction: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(Placeholder)]
    public void Development_keeps_working_with_the_placeholder_or_no_pepper(string? pepper)
    {
        Assert.False(string.IsNullOrWhiteSpace(PasswordPepper.Read(Config(pepper), isProduction: false)));
    }

    private static IConfiguration Config(string? pepper)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [PasswordPepper.ConfigurationKey] = pepper })
            .Build();
    }
}
