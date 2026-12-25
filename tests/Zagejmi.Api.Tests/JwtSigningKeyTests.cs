using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.Extensions.Configuration;

using Xunit;

using Zagejmi.Api.Services;

namespace Zagejmi.Api.Tests;

public sealed class JwtSigningKeyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData(JwtSigningKey.Placeholder)]
    [InlineData("only-31-bytes-long-signing-key!")]
    public void Production_fails_fast_without_a_safe_key(string? key)
    {
        Assert.Throws<InvalidOperationException>(() => JwtSigningKey.EnsureSafe(Config(key), isProduction: true));
    }

    [Fact]
    public void Production_accepts_a_long_secret_key()
    {
        JwtSigningKey.EnsureSafe(Config(TestJwt.Key), isProduction: true);
    }

    [Fact]
    public void Development_keeps_working_with_the_default_key()
    {
        JwtSigningKey.EnsureSafe(Config(JwtSigningKey.Placeholder), isProduction: false);
    }

    [Fact]
    public void Placeholder_is_the_key_shipped_in_appsettings()
    {
        IConfiguration shipped = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
            .Build();

        Assert.Equal(JwtSigningKey.Placeholder, shipped[JwtSigningKey.ConfigurationKey]);
    }

    private static IConfiguration Config(string? key)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [JwtSigningKey.ConfigurationKey] = key })
            .Build();
    }
}
