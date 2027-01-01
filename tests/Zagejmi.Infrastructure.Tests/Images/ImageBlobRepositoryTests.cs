using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using Zagejmi.Domain.Images;
using Zagejmi.Infrastructure.Images.Ctx;
using Zagejmi.Infrastructure.Images.Repositories;

namespace Zagejmi.Infrastructure.Tests.Images;

/// <summary>
///     Runs the picture queries against a real PostgreSQL (set ZAGEJMI_TEST_POSTGRES, see the wallet tests); each run
///     uses its own throw-away database.
/// </summary>
public sealed class ImageBlobRepositoryTests : IAsyncLifetime
{
    private const string ConnectionVariable = "ZAGEJMI_TEST_POSTGRES";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string? serverConnection = Environment.GetEnvironmentVariable(ConnectionVariable);
    private readonly string databaseName = $"zagejmi_test_{Guid.NewGuid():N}";
    private TestContextFactory? factory;

    public async ValueTask InitializeAsync()
    {
        if (this.serverConnection is null)
        {
            return;
        }

        this.factory = new TestContextFactory(
            new NpgsqlConnectionStringBuilder(this.serverConnection) { Database = this.databaseName }.ConnectionString);
        await using BlobImagesContext context = this.factory.CreateDbContext();
        await context.Database.MigrateAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (this.factory is null)
        {
            return;
        }

        await using BlobImagesContext context = this.factory.CreateDbContext();
        await context.Database.EnsureDeletedAsync(Ct);
    }

    [Fact]
    public async Task Finds_pictures_uploaded_for_the_given_profiles()
    {
        Assert.SkipWhen(this.factory is null, $"Set {ConnectionVariable} to run the PostgreSQL picture tests.");
        ImageBlobRepository blobs = new(this.factory!);
        Guid jana = Guid.CreateVersion7();
        Guid eva = Guid.CreateVersion7();
        Guid card = await AddAsync(blobs, $"profiles/{jana}");
        Guid service = await AddAsync(blobs, $"profiles/{jana}/services");
        Guid foreign = await AddAsync(blobs, $"profiles/{Guid.CreateVersion7()}");
        Guid evaCard = await AddAsync(blobs, $"profiles/{eva}");

        Assert.Equal(new[] { card, service }.Order(), (await blobs.GetIdsByProfilesAsync([jana], Ct)).Order());
        Assert.Equal(new[] { card, service, evaCard }.Order(), (await blobs.GetIdsByProfilesAsync([jana, eva], Ct)).Order());
        Assert.Empty(await blobs.GetIdsByProfilesAsync([], Ct));
        Assert.NotNull(await blobs.GetByIdAsync(foreign, Ct));
    }

    private static async Task<Guid> AddAsync(ImageBlobRepository blobs, string folder)
    {
        Guid id = Guid.CreateVersion7();
        await blobs.AddAsync(
            new ImageBlob
            {
                Id = id,
                BlobKey = $"{folder}/{id}.webp",
                ContentType = "image/webp",
                SizeBytes = 1,
                Width = 1,
                Height = 1,
                CreatedAt = DateTimeOffset.UnixEpoch,
                Sha256Hash = $"{id:N}{id:N}",
            },
            Ct);
        return id;
    }

    private sealed class TestContextFactory(string connection) : IDbContextFactory<BlobImagesContext>
    {
        private readonly DbContextOptions<BlobImagesContext> options = new DbContextOptionsBuilder<BlobImagesContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "image_blobs"))
            .Options;

        public BlobImagesContext CreateDbContext() => new(this.options);
    }
}
