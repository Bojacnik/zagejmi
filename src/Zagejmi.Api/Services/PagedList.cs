using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Shared;

namespace Zagejmi.Api.Services;

/// <summary>
///     A list that loads page by page ("Načíst další").
/// </summary>
/// <typeparam name="T">The result item.</typeparam>
public sealed class PagedList<T>
{
    private int loadedPages;

    /// <summary>
    ///     Gets the loaded items.
    /// </summary>
    public List<T> Items { get; } = [];

    /// <summary>
    ///     Gets how many items match in total.
    /// </summary>
    public int TotalCount { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether there is more to load.
    /// </summary>
    public bool HasMore => this.Items.Count < this.TotalCount;

    /// <summary>
    ///     Gets a value indicating whether the next page is loading.
    /// </summary>
    public bool IsLoading { get; private set; }

    /// <summary>
    ///     Loads and appends the next page.
    /// </summary>
    /// <param name="fetch">Loads the page with the given 1-based number.</param>
    /// <returns>An error message, or <see langword="null" /> on success.</returns>
    public async Task<string?> LoadNextAsync(Func<int, Task<Result<PagedResult<T>>>> fetch)
    {
        this.IsLoading = true;
        try
        {
            Result<PagedResult<T>> result = await fetch(this.loadedPages + 1);
            if (result.IsFailure)
            {
                return result.Error!.Message;
            }

            this.loadedPages++;
            this.Items.AddRange(result.Value.Items);
            this.TotalCount = result.Value.TotalCount;
            return null;
        }
        finally
        {
            this.IsLoading = false;
        }
    }
}
