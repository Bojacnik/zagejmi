using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.JSInterop;

using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Services;

/// <summary>
///     What the visitor's browser remembers for them: the players in their party and their own rank in each game. It works
///     without an account and never leaves the browser's local storage, except to show the right players.
/// </summary>
public sealed class VisitorMemory
{
    /// <summary>
    ///     The most players a party can have.
    /// </summary>
    public const int PartySize = 5;

    private const string StorageKey = "zagejmi.visitor";

    private readonly IJSRuntime js;
    private List<Guid> party = [];
    private Dictionary<string, string> ranks = [];

    /// <summary>
    ///     Initializes a new instance of the <see cref="VisitorMemory" /> class.
    /// </summary>
    /// <param name="js">Reaches the browser's local storage.</param>
    public VisitorMemory(IJSRuntime js)
    {
        this.js = js;
    }

    /// <summary>
    ///     Raised whenever the party or a rank changes.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    ///     Gets a value indicating whether the browser was asked already; it cannot be while the page is prerendered.
    /// </summary>
    public bool IsLoaded { get; private set; }

    /// <summary>
    ///     Gets the players in the party, in the order they were added.
    /// </summary>
    public IReadOnlyList<Guid> Party => this.party;

    /// <summary>
    ///     Gets the visitor's own rank in a game.
    /// </summary>
    /// <param name="gameKey">The game.</param>
    /// <returns>The rank key, or <see langword="null" /> when the visitor did not say.</returns>
    public string? RankIn(string? gameKey) => gameKey is null ? null : this.ranks.GetValueOrDefault(gameKey);

    /// <summary>
    ///     Reads what the browser remembers, once.
    /// </summary>
    /// <returns>A task that completes when it is read.</returns>
    public async Task LoadAsync()
    {
        if (!this.IsLoaded && await this.ReadAsync())
        {
            this.Changed?.Invoke();
        }
    }

    /// <summary>
    ///     Adds a player to the party, or removes them when they are in it.
    /// </summary>
    /// <param name="profileId">The player profile.</param>
    /// <returns><see langword="false" /> when the party is full and nothing changed.</returns>
    public async Task<bool> ToggleAsync(Guid profileId)
    {
        bool wasIn = this.party.Contains(profileId);

        // Another tab may have changed the party since.
        await this.ReadAsync();
        this.party.Remove(profileId);
        if (!wasIn && this.party.Count >= PartySize)
        {
            this.Changed?.Invoke();
            return false;
        }

        if (!wasIn)
        {
            this.party.Add(profileId);
        }

        await this.WriteAsync();
        return true;
    }

    /// <summary>
    ///     Forgets the players of the party who are no longer on Zagejmi, so they do not take up a place.
    /// </summary>
    /// <param name="profileIds">The players who are.</param>
    /// <returns>A task that completes when it is stored.</returns>
    public async Task KeepAsync(IReadOnlyCollection<Guid> profileIds)
    {
        if (this.party.RemoveAll(id => !profileIds.Contains(id)) > 0)
        {
            await this.WriteAsync();
        }
    }

    /// <summary>
    ///     Remembers the visitor's own rank in a game.
    /// </summary>
    /// <param name="gameKey">The game.</param>
    /// <param name="rankKey">The rank, or <see langword="null" /> to forget it.</param>
    /// <returns>A task that completes when it is stored.</returns>
    public async Task SetRankAsync(string gameKey, string? rankKey)
    {
        await this.ReadAsync();
        if (GameCatalog.Find(gameKey)?.FindRank(rankKey) is { } rank)
        {
            this.ranks[gameKey] = rank.Key;
        }
        else
        {
            this.ranks.Remove(gameKey);
        }

        await this.WriteAsync();
    }

    private async Task<bool> ReadAsync()
    {
        try
        {
            string? json = await this.js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            Stored? stored = json is null ? null : JsonSerializer.Deserialize<Stored>(json);

            // Anyone can edit their local storage, so only what makes sense is taken over.
            this.party = [.. (stored?.Party ?? []).Distinct().Take(PartySize)];
            this.ranks = (stored?.Ranks ?? [])
                .Where(r => GameCatalog.Find(r.Key)?.FindRank(r.Value) is not null)
                .ToDictionary();
        }
        catch (InvalidOperationException)
        {
            // During static prerender, JS interop is unavailable.
            return false;
        }
        catch (Exception ex) when (ex is JsonException or JSException or JSDisconnectedException or OperationCanceledException)
        {
            // Unreadable or blocked storage: the visitor starts afresh, for this visit at least.
        }

        this.IsLoaded = true;
        return true;
    }

    private async Task WriteAsync()
    {
        try
        {
            await this.js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(new Stored(this.party, this.ranks)));
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or OperationCanceledException)
        {
            // Blocked or full storage: it is remembered until the page closes.
        }

        this.Changed?.Invoke();
    }

    private sealed record Stored(List<Guid>? Party, Dictionary<string, string>? Ranks);
}
