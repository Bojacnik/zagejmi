using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Infrastructure.Profiles.Ctx;
using Zagejmi.Infrastructure.Profiles.Records;

namespace Zagejmi.Infrastructure.Profiles.Repositories;

/// <summary>
///     Implements <see cref="IProfileEraser" /> on the profiles database.
/// </summary>
public sealed class ProfileEraser : IProfileEraser
{
    private readonly IDbContextFactory<ProfilesContext> contextFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProfileEraser" /> class.
    /// </summary>
    /// <param name="contextFactory">Factory for <see cref="ProfilesContext" /> instances.</param>
    public ProfileEraser(IDbContextFactory<ProfilesContext> contextFactory)
    {
        this.contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> EraseAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await using ProfilesContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        List<Guid?> pictures = [];
        CustomerProfileRecord? customer = await context.Customers
            .SingleOrDefaultAsync(c => c.UserId == userId && c.ErasedAt == null, cancellationToken);
        if (customer is not null)
        {
            pictures.Add(customer.ProfilePictureId);
            await context.Subscriptions.Where(s => s.Subscriber.Id == customer.Id).ExecuteDeleteAsync(cancellationToken);

            // The column is unique, so the ID takes the name's place and the name becomes free.
            customer.DisplayName = customer.Id.ToString();
            customer.ProfilePictureId = null;
            customer.ErasedAt = now;
        }

        PlayerProfileRecord? player = await context.Players
            .SingleOrDefaultAsync(p => p.UserId == userId && p.ErasedAt == null, cancellationToken);
        if (player is not null)
        {
            pictures.AddRange([player.CardProfilePictureId, player.BannerPictureId, player.BackgroundServicesPictureId]);
            pictures.AddRange(await context.PlayerServices
                .Where(s => s.PlayerProfileId == player.Id)
                .Select(s => s.ImageId)
                .ToListAsync(cancellationToken));
            await context.Subscriptions.Where(s => s.Subscribed.Id == player.Id).ExecuteDeleteAsync(cancellationToken);
            await context.PlayerServices.Where(s => s.PlayerProfileId == player.Id).ExecuteDeleteAsync(cancellationToken);
            await context.PlayerReviews.Where(r => r.PlayerProfileId == player.Id).ExecuteDeleteAsync(cancellationToken);
            await context.ServiceReviews.Where(r => r.PlayerProfileId == player.Id).ExecuteDeleteAsync(cancellationToken);

            player.DisplayName = player.Id.ToString();
            player.Description = null;
            player.CardProfilePictureId = null;
            player.BannerPictureId = null;
            player.BackgroundServicesPictureId = null;
            player.ErasedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);
        IReadOnlyList<Guid> unused = await WithoutUsedAsync(
            context,
            [.. pictures.OfType<Guid>().Distinct()],
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return unused;
    }

    /// <inheritdoc />
    public async Task DeleteWrittenReviewsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using ProfilesContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        IQueryable<Guid> authors = context.Customers.Where(c => c.UserId == userId).Select(c => c.Id);
        await context.PlayerReviews.Where(r => authors.Contains(r.AuthorProfileId)).ExecuteDeleteAsync(cancellationToken);
        await context.ServiceReviews.Where(r => authors.Contains(r.AuthorProfileId)).ExecuteDeleteAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> CountWrittenReviewsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using ProfilesContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        IQueryable<Guid> authors = context.Customers.Where(c => c.UserId == userId).Select(c => c.Id);
        return await context.PlayerReviews.CountAsync(r => authors.Contains(r.AuthorProfileId), cancellationToken)
               + await context.ServiceReviews.CountAsync(r => authors.Contains(r.AuthorProfileId), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetUnusedPicturesAsync(
        IReadOnlyCollection<Guid> pictureIds,
        CancellationToken cancellationToken = default)
    {
        await using ProfilesContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await WithoutUsedAsync(context, [.. pictureIds], cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetAbandonedUserIdsAsync(
        DateTimeOffset createdBefore,
        int take,
        CancellationToken cancellationToken = default)
    {
        await using ProfilesContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Customers
            .Where(c => c.ErasedAt == null && c.CreatedAt < createdBefore)
            .Select(c => c.UserId)
            .Union(context.Players
                .Where(p => p.ErasedAt == null && p.CreatedAt < createdBefore)
                .Select(p => p.UserId))
            .Where(id => !context.ProfileOwners.Any(u => u.Id == id))
            .OrderBy(id => id)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetErasedProfileIdsAsync(CancellationToken cancellationToken = default)
    {
        await using ProfilesContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Customers.Where(c => c.ErasedAt != null).Select(c => c.Id)
            .Concat(context.Players.Where(p => p.ErasedAt != null).Select(p => p.Id))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    ///     Identical pictures are stored once, so somebody else may show the same file.
    /// </summary>
    private static async Task<IReadOnlyList<Guid>> WithoutUsedAsync(
        ProfilesContext context,
        List<Guid> pictures,
        CancellationToken cancellationToken)
    {
        if (pictures.Count == 0)
        {
            return [];
        }

        List<Guid?> candidates = [.. pictures];
        List<Guid?> used = await context.Customers.Select(c => c.ProfilePictureId)
            .Concat(context.Players.Select(p => p.CardProfilePictureId))
            .Concat(context.Players.Select(p => p.BannerPictureId))
            .Concat(context.Players.Select(p => p.BackgroundServicesPictureId))
            .Concat(context.PlayerServices.Select(s => s.ImageId))
            .Where(id => candidates.Contains(id))
            .Distinct()
            .ToListAsync(cancellationToken);
        return [.. pictures.Where(id => !used.Contains(id))];
    }
}
