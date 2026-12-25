# Player Catalog Home Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** The home page is the player catalog; everything explanatory lives on /about.
**Architecture:** Player search gains a game filter and returns a `PlayerOffer` per card. Home.razor absorbs People.razor.
**Tech Stack:** ASP.NET Core, Blazor Server, EF Core (PostgreSQL), Tailwind v4, xUnit v3.
**Spec:** docs/superpowers/specs/2026-12-24-player-catalog-home-design.md

## Global Constraints
- No build warnings (StyleCop); Czech UI copy; no migration; works from 360 px.

## Review Focus
- Player without an available service: card without price, no crash (`PlayerOffer.From` returns null).
- Unknown `?game=`: ignored on the page, validation error in the API.
- Unavailable services never set the price or match the game filter.
- Old `/people?gender=Women` links keep the group.
- Opening and closing a player keeps the filters.

### Task 1: Offer and game filter
**Files:** `Application/Profiles/SearchPlayers/{PlayerOffer,PlayerListItem,SearchPlayersQuery,SearchPlayersHandler}.cs`,
`IProfileRepository`, `ProfileRepository`, `PlayersController`; tests `PlayerOfferTests`, `ServiceSearchTests`.
**Produces:** `PlayerOffer(string? GameKey, string? RankKey, long Price, string? PriceUnit, bool IsFrom)`,
`PlayerOffer.From(IEnumerable<PlayerService>, string? gameKey)`, `SearchPlayersQuery.GameKey`,
`SearchPlayersAsync(search, gender, gameKey, skip, take, ct)`, `GetAvailableServicesAsync(playerProfileIds, ct)`.
- [x] Failing tests, implementation, green, commit

### Task 2: Catalog page, navigation, /about, redirect
**Files:** `Services/PlayersLink.cs`, `Home.razor`, `About.razor`, `Elements/PlayerCard.razor`, `NavbarMenu`, `SidebarMenu`,
`SidebarStateService`, `Program.cs`; delete `People.razor`, `ServicesLink.For`; update navigation tests.
**Produces:** `PlayersLink.For(string? gameKey, GenderGroup? gender, Guid? playerId = null)`, `PlayersLink.Group(string?)`.
- [x] Failing tests, implementation, green, commit

### Task 3: Check in the browser and update docs
- [x] Seed local data; desktop and 360 px; empty state; popup keeps filters; Blueprint MARKET-001/002; commit
