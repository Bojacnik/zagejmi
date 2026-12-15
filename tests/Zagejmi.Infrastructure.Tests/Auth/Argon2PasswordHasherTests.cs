using System;
using System.Security.Cryptography;
using System.Text;

using Konscious.Security.Cryptography;

using Xunit;

using Zagejmi.Infrastructure.Auth.Passwords;

namespace Zagejmi.Infrastructure.Tests.Auth;

public sealed class Argon2PasswordHasherTests
{
    private const string Pepper = "test-pepper-0123456789abcdef0123456789abcdef";

    [Fact]
    public void New_hash_verifies_with_the_same_pepper()
    {
        Argon2PasswordHasher hasher = new(Pepper);

        string hash = hasher.Hash("heslo123");

        Assert.True(hasher.Verify(hash, "heslo123"));
        Assert.False(hasher.Verify(hash, "spatne"));
        Assert.False(hasher.NeedsRehash(hash));
    }

    [Fact]
    public void New_hash_is_versioned_and_does_not_verify_with_a_different_pepper()
    {
        string hash = new Argon2PasswordHasher(Pepper).Hash("heslo123");

        Assert.StartsWith("v2$", hash, StringComparison.Ordinal);
        Assert.False(new Argon2PasswordHasher("another-pepper-0123456789abcdef0123456789").Verify(hash, "heslo123"));
    }

    [Fact]
    public void Legacy_unpeppered_hash_still_verifies_and_needs_a_rehash()
    {
        Argon2PasswordHasher hasher = new(Pepper);
        string legacy = LegacyHash("heslo123");

        Assert.True(hasher.Verify(legacy, "heslo123"));
        Assert.False(hasher.Verify(legacy, "spatne"));
        Assert.True(hasher.NeedsRehash(legacy));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64 !!")]
    [InlineData("v2$not base64 !!")]
    [InlineData("v2$AAAA")]
    [InlineData("v9$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Malformed_hash_never_verifies(string stored)
    {
        Assert.False(new Argon2PasswordHasher(Pepper).Verify(stored, "heslo123"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_pepper_is_rejected(string pepper)
    {
        Assert.Throws<ArgumentException>(() => new Argon2PasswordHasher(pepper));
    }

    // The format used before S-04: Base64(salt[16] + hash[16]) with no pepper.
    private static string LegacyHash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        using Argon2id argon = new(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            Iterations = 4,
            MemorySize = 1024 * 16,
            DegreeOfParallelism = 2,
        };

        byte[] hash = argon.GetBytes(16);
        byte[] result = new byte[32];
        salt.CopyTo(result, 0);
        hash.CopyTo(result, 16);
        return Convert.ToBase64String(result);
    }
}
