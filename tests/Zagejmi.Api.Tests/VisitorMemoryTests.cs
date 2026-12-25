using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.JSInterop;

using Xunit;

using Zagejmi.Api.Localization;
using Zagejmi.Api.Services;
using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The party and the ranks the browser remembers.
/// </summary>
public sealed class VisitorMemoryTests
{
    [Fact]
    public async Task Party_and_rank_are_there_on_the_next_visit()
    {
        Browser browser = new();
        Guid player = Guid.CreateVersion7();
        VisitorMemory first = new(browser);
        await first.LoadAsync();
        Assert.True(await first.ToggleAsync(player));
        await first.SetRankAsync("valorant", "gold");

        VisitorMemory next = new(browser);
        Assert.Empty(next.Party);
        await next.LoadAsync();
        Assert.Equal([player], next.Party);
        Assert.Equal("gold", next.RankIn("valorant"));
        Assert.Null(next.RankIn("dota-2"));

        await next.ToggleAsync(player);
        await next.SetRankAsync("valorant", null);
        Assert.Empty(next.Party);
        Assert.Null(next.RankIn("valorant"));
    }

    [Fact]
    public async Task A_full_party_takes_nobody_else_but_can_be_left()
    {
        VisitorMemory memory = new(new Browser());
        Guid[] players = [.. Enumerable.Range(0, VisitorMemory.PartySize).Select(_ => Guid.CreateVersion7())];
        foreach (Guid player in players)
        {
            Assert.True(await memory.ToggleAsync(player));
        }

        Assert.False(await memory.ToggleAsync(Guid.CreateVersion7()));
        Assert.Equal(players, memory.Party);
        Assert.True(await memory.ToggleAsync(players[0]));
        Assert.Equal(players[1..], memory.Party);
    }

    [Fact]
    public async Task Two_tabs_do_not_overwrite_each_other()
    {
        Browser browser = new();
        VisitorMemory one = new(browser);
        VisitorMemory two = new(browser);
        await one.LoadAsync();
        await two.LoadAsync();
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();

        await one.ToggleAsync(a);
        await two.ToggleAsync(b);

        Assert.Equal([a, b], two.Party);
    }

    [Fact]
    public async Task Players_who_left_make_room()
    {
        VisitorMemory memory = new(new Browser());
        Guid stays = Guid.CreateVersion7();
        await memory.ToggleAsync(stays);
        await memory.ToggleAsync(Guid.CreateVersion7());

        await memory.KeepAsync([stays]);

        Assert.Equal([stays], memory.Party);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"Ranks\":{\"valorant\":\"no-such-rank\",\"no-such-game\":\"gold\"}}")]
    public async Task Nonsense_in_the_browser_is_ignored(string stored)
    {
        VisitorMemory memory = new(new Browser { Stored = stored });

        await memory.LoadAsync();

        Assert.True(memory.IsLoaded);
        Assert.Empty(memory.Party);
        Assert.Null(memory.RankIn("valorant"));
        Assert.Null(memory.RankIn("no-such-game"));
    }

    [Fact]
    public async Task Prerendering_leaves_it_for_later_and_blocked_storage_still_works_for_the_visit()
    {
        Browser browser = new() { Error = new InvalidOperationException() };
        VisitorMemory memory = new(browser);
        await memory.LoadAsync();
        Assert.False(memory.IsLoaded);

        browser.Error = new JSException("SecurityError");
        await memory.LoadAsync();
        Assert.True(await memory.ToggleAsync(Guid.CreateVersion7()));
        Assert.True(await memory.ToggleAsync(Guid.CreateVersion7()));
        Assert.Equal(2, memory.Party.Count);
    }

    [Theory]
    [InlineData("gold", "Gold, stejně jako ty")]
    [InlineData("platinum", "Platinum, o 1 rank výš než ty")]
    [InlineData("iron", "Iron, o 3 ranky níž než ty")]
    [InlineData("radiant", "Radiant, o 5 ranků výš než ty")]
    public void Ranks_are_compared_in_correct_czech(string theirs, string expected)
    {
        Game valorant = GameCatalog.Find("valorant")!;

        Assert.Equal(expected, CzechLabels.RankAgainstMine(valorant.FindRank(theirs)!, valorant.FindRank("gold")!));
    }

    [Fact]
    public void The_party_is_part_of_the_address()
    {
        PlayersFilter filter = new("valorant", Party: true);

        Assert.Equal("/?game=valorant&party=1", PlayersLink.For(filter));
        Assert.Equal(filter, PlayersLink.Parse("valorant", party: "1"));
    }

    /// <summary>A browser with a local storage of one item.</summary>
    private sealed class Browser : IJSRuntime
    {
        public string? Stored { get; set; }

        public Exception? Error { get; set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (this.Error is { } error)
            {
                throw error;
            }

            if (identifier == "localStorage.setItem")
            {
                this.Stored = (string?)args![1];
                return default;
            }

            return ValueTask.FromResult((TValue)(object?)this.Stored!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
#pragma warning disable BL0016 // The errors are the point of this fake.
            this.InvokeAsync<TValue>(identifier, args);
#pragma warning restore BL0016
    }
}
