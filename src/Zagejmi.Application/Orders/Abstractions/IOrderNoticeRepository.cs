using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Orders.Notices;

namespace Zagejmi.Application.Orders.Abstractions;

/// <summary>
///     How a stored order email ended.
/// </summary>
public enum OrderNoticeResult
{
    /// <summary>The mail server took it.</summary>
    Sent,

    /// <summary>It no longer made sense, or there was nobody to send it to.</summary>
    Skipped,

    /// <summary>Every attempt failed.</summary>
    Failed,
}

/// <summary>
///     A stored order email that is due.
/// </summary>
/// <param name="Id">The ID of the stored email.</param>
/// <param name="OrderId">The order.</param>
/// <param name="Kind">What it is about.</param>
/// <param name="Recipient">Who gets it.</param>
/// <param name="Attempts">How many attempts have failed so far.</param>
public sealed record DueOrderNotice(
    Guid Id,
    Guid OrderId,
    OrderNoticeKind Kind,
    OrderNoticeRecipient Recipient,
    int Attempts);

/// <summary>
///     The stored order emails. <see cref="IOrderRepository" /> adds them together with the order change.
/// </summary>
public interface IOrderNoticeRepository
{
    /// <summary>
    ///     Gets the unfinished emails whose time has come, the longest waiting first.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="take">The most to return.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The due emails.</returns>
    Task<IReadOnlyList<DueOrderNotice>> GetDueAsync(DateTimeOffset now, int take, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Marks an email as done.
    /// </summary>
    /// <param name="id">The stored email.</param>
    /// <param name="result">How it ended.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when it is stored.</returns>
    Task CompleteAsync(Guid id, OrderNoticeResult result, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Counts a failed attempt and plans the next one.
    /// </summary>
    /// <param name="id">The stored email.</param>
    /// <param name="sendAfter">When to try again.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when it is stored.</returns>
    Task RetryAsync(Guid id, DateTimeOffset sendAfter, CancellationToken cancellationToken = default);
}
