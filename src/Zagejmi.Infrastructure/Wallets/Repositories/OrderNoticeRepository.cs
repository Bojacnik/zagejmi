using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Orders.Notices;
using Zagejmi.Infrastructure.Wallets.Ctx;
using Zagejmi.Infrastructure.Wallets.Records;

namespace Zagejmi.Infrastructure.Wallets.Repositories;

/// <summary>
///     PostgreSQL implementation of <see cref="IOrderNoticeRepository" />.
/// </summary>
public sealed class OrderNoticeRepository : IOrderNoticeRepository
{
    private readonly IDbContextFactory<WalletsContext> contextFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="OrderNoticeRepository" /> class.
    /// </summary>
    /// <param name="contextFactory">Creates short-lived contexts.</param>
    public OrderNoticeRepository(IDbContextFactory<WalletsContext> contextFactory)
    {
        this.contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DueOrderNotice>> GetDueAsync(
        DateTimeOffset now,
        int take,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.OrderNotices
            .Where(n => n.CompletedAt == null && n.SendAfter <= now)
            .OrderBy(n => n.SendAfter)
            .ThenBy(n => n.Id)
            .Take(take)
            .Select(n => new DueOrderNotice(n.Id, n.OrderId, n.Kind, n.Recipient, n.Attempts))
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task CompleteAsync(
        Guid id,
        OrderNoticeResult result,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await context.OrderNotices
            .Where(n => n.Id == id)
            .ExecuteUpdateAsync(
                set => set.SetProperty(n => n.CompletedAt, now).SetProperty(n => n.Result, result),
                cancellationToken);
    }

    /// <inheritdoc />
    public async Task RetryAsync(Guid id, DateTimeOffset sendAfter, CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await context.OrderNotices
            .Where(n => n.Id == id)
            .ExecuteUpdateAsync(
                set => set.SetProperty(n => n.SendAfter, sendAfter).SetProperty(n => n.Attempts, n => n.Attempts + 1),
                cancellationToken);
    }

    /// <summary>
    ///     Creates the row of a new email.
    /// </summary>
    /// <param name="orderId">The order.</param>
    /// <param name="notice">The email.</param>
    /// <returns>The row.</returns>
    internal static OrderNoticeRecord ToRecord(Guid orderId, OrderNotice notice) => new()
    {
        Id = Guid.CreateVersion7(),
        OrderId = orderId,
        Kind = notice.Kind,
        Recipient = notice.Recipient,
        SendAfter = notice.SendAfter,
    };
}
