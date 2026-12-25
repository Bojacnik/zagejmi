using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Orders.Messages;
using Zagejmi.Application.Orders.Notices;
using Zagejmi.Domain.Orders;
using Zagejmi.Infrastructure.Wallets.Ctx;
using Zagejmi.Infrastructure.Wallets.Records;

namespace Zagejmi.Infrastructure.Wallets.Repositories;

/// <summary>
///     PostgreSQL implementation of <see cref="IOrderMessageRepository" />.
/// </summary>
public sealed class OrderMessageRepository : IOrderMessageRepository
{
    private readonly IDbContextFactory<WalletsContext> contextFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="OrderMessageRepository" /> class.
    /// </summary>
    /// <param name="contextFactory">Creates short-lived contexts.</param>
    public OrderMessageRepository(IDbContextFactory<WalletsContext> contextFactory)
    {
        this.contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async Task<OrderMessageOutcome> AddAsync(OrderMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // The lock keeps the order open until the message is stored and lets messages in one at a time.
        List<OrderRecord> order = await context.Orders
            .FromSql($"""SELECT * FROM wallets."Orders" WHERE "Id" = {message.OrderId} FOR UPDATE""")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (order.Count == 0 || !OrderMessage.CanWrite(order[0].Status))
        {
            return OrderMessageOutcome.OrderClosed;
        }

        IQueryable<OrderMessageRecord> thread = context.OrderMessages.Where(m => m.OrderId == message.OrderId);
        if (await thread.CountAsync(cancellationToken) >= OrderMessage.MaxPerOrder)
        {
            return OrderMessageOutcome.TooMany;
        }

        if (!await thread.AnyAsync(m => m.From == message.From && m.ReadAt == null, cancellationToken))
        {
            context.OrderNotices.Add(OrderNoticeRepository.ToRecord(message.OrderId, OrderNotices.For(message)));
        }

        context.OrderMessages.Add(ToRecord(message));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return OrderMessageOutcome.Saved;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrderMessage>> GetAsync(
        IReadOnlyCollection<Guid> orderIds,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.OrderMessages
            .Where(m => orderIds.Contains(m.OrderId))
            .OrderBy(m => m.SentAt)
            .ThenBy(m => m.Id)
            .Select(m => new OrderMessage(m.Id, m.OrderId, m.From, m.Text, m.SentAt, m.ReadAt))
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> HasUnreadAsync(Guid orderId, OrderRole reader, CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.OrderMessages.AnyAsync(
            m => m.OrderId == orderId && m.From != reader && m.ReadAt == null,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task MarkReadAsync(
        IReadOnlyCollection<Guid> messageIds,
        OrderRole reader,
        Guid readerProfileId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        IQueryable<Guid> ownOrders = context.Orders
            .Where(o => (reader == OrderRole.Customer ? o.CustomerProfileId : o.PlayerProfileId) == readerProfileId)
            .Select(o => o.Id);
        await context.OrderMessages
            .Where(m => messageIds.Contains(m.Id) && m.From != reader && m.ReadAt == null && ownOrders.Contains(m.OrderId))
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.ReadAt, now), cancellationToken);
    }

    /// <inheritdoc />
    public async Task RemoveFromClosedAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await context.OrderMessages
            .Where(m => context.Orders.Any(o =>
                o.Id == m.OrderId
                && (o.Status == OrderStatus.Completed || o.Status == OrderStatus.Cancelled)
                && profileIds.Contains(m.From == OrderRole.Customer ? o.CustomerProfileId : o.PlayerProfileId)))
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    ///     Creates the row of a message.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The row.</returns>
    internal static OrderMessageRecord ToRecord(OrderMessage message) => new()
    {
        Id = message.Id,
        OrderId = message.OrderId,
        From = message.From,
        Text = message.Text,
        SentAt = message.SentAt,
        ReadAt = message.ReadAt,
    };
}
