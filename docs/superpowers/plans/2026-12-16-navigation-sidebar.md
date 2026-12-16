# Navigation: navbar between pages, sidebar within a page — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The navbar switches between main pages (no "Profil" item, a user menu Profil / Nastavení / Odhlásit), and the sidebar only switches within the current page's topic, defined centrally from the URL.

**Architecture:** `SidebarMenu.For(SidebarContext)` becomes a pure function of the current URL, sign-in/admin state and the user's profiles (from `ActiveProfileService`); it also decides which link is active. `Sidebar.razor` only renders it. Settings move from `/profile` to a new `/profile/settings` page. In-page tab rows the sidebar replaces are removed. Navbar items and the user menu come from small pure helpers so they are unit-testable.

**Tech Stack:** .NET 11, Blazor Server (InteractiveServer), Tailwind 4, xUnit v3. No bUnit in the repo: logic is tested through pure helpers and prerendered HTML; signed-in markup is checked in the browser.

**Spec:** `docs/superpowers/specs/2026-12-16-navigation-sidebar-design.md`

## Global Constraints

- Work on branch `feat/ui-sidebar` (PR #47); one commit per task, message ending with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- UI copy in Czech, exactly as the spec's table names it.
- Build: `dotnet build Zagejmi.slnx -c Release` must have no new warnings (StyleCop/analyzers; NU1903 is pre-existing).
- Tests: `dotnet test Zagejmi.slnx -c Release` — all pass (PostgreSQL tests skip without `ZAGEJMI_TEST_POSTGRES`).
- Every sidebar and user-menu link must match an existing `@page` route (reuse `SidebarMenuTests.PageExists`).
- Do not touch `ProfileSwitch` or `WalletBadge` behaviour; they stay in the navbar.

## Review Focus

- Query-sensitive highlighting: on `/people?gender=Women` only "Hráčky" is active; on `/people` only "Přehled"; on `/players/{id}?gender=Men` "Hráči" is active (People keeps `?gender` on player links).
- Ghost mode on `/profile?type=Player`: header and active link show the player profile although `ActiveProfileService.Active` is Customer.
- Navbar profile switch while on `/profile?type=Player`: page, URL and sidebar must not disagree (Task 3 replaces the URL).
- User with no profile: sidebar on `/profile` has no header and offers both "Vytvořit profil …" links; user-menu button falls back to the account username.
- Mobile: after choosing a sidebar link or a user-menu item, the slide-out sidebar / mobile menu / dropdown closes.

---

### Task 1: Settings page `/profile/settings`

**Files:**
- Create: `src/Zagejmi.Api/Components/Pages/ProfileSettings.razor`
- Modify: `src/Zagejmi.Api/Components/Pages/Profile.razor` (remove the Výchozí profil, Režim ducha and Účet sections, ~L360–437, and code only they use)
- Test: `tests/Zagejmi.Api.Tests/SidebarMenuTests.cs`

**Interfaces:**
- Produces: route `/profile/settings`; anchor ids `account`, `default-profile`, `ghost-mode` on the three sections.

- [ ] **Step 1: Write the failing test**

```csharp
[Fact]
public void Settings_has_its_own_page()
{
    Assert.True(PageExists("/profile/settings"));
}
```

- [ ] **Step 2: Run it** — `dotnet test tests/Zagejmi.Api.Tests -c Release --filter Settings_has_its_own_page` → FAIL.
- [ ] **Step 3: Create `ProfileSettings.razor`** with `@page "/profile/settings"`, `[Authorize]`-equivalent handling the same as `Profile.razor` (same cascading `AuthenticationState`, same "not signed in" behaviour), title `Nastavení – Zagejmi`, `<h1>Nastavení</h1>`. Move the three sections verbatim with their state and handlers (`SetDefaultProfileAsync`, `ToggleGhostModeAsync`, `username/email/userId/authenticationType`, `isGhostMode`, `defaultProfile`, error/saving fields). Order: Účet (`id="account"`), Výchozí profil (`id="default-profile"`, only when the user has more than one profile), Režim ducha (`id="ghost-mode"`). Load profiles via `ActiveProfileService.LoadAsync(userId, force: true)` / its `View` rather than duplicating the query, and call `ActiveProfiles.LoadAsync(..., force: true)` after a default/ghost change as `Profile.razor` does today.
- [ ] **Step 4: Remove the three sections and now-unused code from `Profile.razor`.** Build must be warning-free.
- [ ] **Step 5: Run the test** → PASS; run `dotnet build Zagejmi.slnx -c Release` → no new warnings.
- [ ] **Step 6: Commit** `Settings move to /profile/settings`.

### Task 2: Central sidebar from the URL

**Files:**
- Modify: `src/Zagejmi.Api/Services/SidebarMenu.cs`, `src/Zagejmi.Api/Services/SidebarStateService.cs`, `src/Zagejmi.Api/Components/Layout/Sidebar.razor`
- Test: `tests/Zagejmi.Api.Tests/SidebarMenuTests.cs` (rewrite the `For(section, …)` tests; keep `PageExists`, `TemplateToRegex`, `The_section_follows_the_page`)

**Interfaces:**
- Produces:
  - `public sealed record SidebarLink(string Href, string Label, bool IsActive = false);` (drop `NavLinkMatch`)
  - `public sealed record SidebarHeader(string DisplayName, string? ImageUrl);`
  - `public sealed record SidebarGroup(string Title, SidebarHeader? Header, IReadOnlyList<SidebarLink> Links);`
  - `public sealed record SidebarContext(string Uri, bool IsAuthenticated, bool IsAdmin, UserProfilesView? Profiles, ProfileType ActiveProfile);`
  - `public static SidebarGroup? SidebarMenu.For(SidebarContext context)`
  - `SidebarStateService.CurrentUri` (string, set by `SetSelectedPageFromUri`, which now notifies whenever the URI changes, not only the section)

- [ ] **Step 1: Write the failing tests** (helper `Ctx(string pathAndQuery, bool auth = true, bool admin = false, UserProfilesView? profiles = null, ProfileType active = ProfileType.Customer)`; profile fixtures `Customer("Zák", imageId)`, `Player("Hráč", null)`; `Ctx` prefixes `http://localhost` because `SidebarContext.Uri` is absolute, as `NavigationManager.Uri` is):
  - `No_sidebar_outside_the_topics`: `For` returns null for `/`, `/login`, `/register`, `/not-found`, `/verify-email`, `/dashboard`.
  - `Every_link_opens_an_existing_page` (theory over every URI in the spec table × visitor/user/admin × profiles none/customer/both): all `Href`s pass `PageExists`.
  - `People_tabs`: `/people` → hrefs `["/people", "/people?gender=Women", "/people?gender=Men", "/people?gender=Others", "/people?gender=All"]`, labels `Přehled, Hráčky, Hráči, Ostatní, Všichni`, title `Hráči`; only `Přehled` active.
  - `Query_decides_the_active_tab`: `/people?gender=Women` → only `Hráčky` active; `/players/{guid}?gender=Men` → only `Hráči` active; `/services?gender=All` → only `Všichni` active, hrefs based on `/services`, title `Služby`.
  - `Orders_links`: `/orders/incoming` → `Moje objednávky`, `Objednávky mých služeb` (active); admin adds `Nahlášené objednávky` `/admin/orders`; `/admin/orders` for admin → that link active. Visitor on `/orders` → null.
  - `Wallet_parts`: `/wallet` → `Zůstatek` `/wallet#balance`, `Historie` `/wallet#history`; no `bonus` link.
  - `Profile_header_follows_the_shown_profile`: both profiles, active Customer, `/profile?type=Player` → header `DisplayName == "Hráč"`, `ImageUrl == null`; link `/profile?type=Player` active; `/profile` → header customer, `ImageUrl == ImageUrls.For(imageId)`.
  - `Profile_parts_per_type`: shown Player → contains `Moje služby` `/profile?type=Player#services`, no `#stats`; shown Customer → contains `Statistiky` `/profile?type=Customer#stats`, no `#services`.
  - `Missing_profiles_can_be_created`: customer only → link `/profile?create=Player` labelled `Vytvořit profil hráče` (`hráčky` for feminine `GrammaticalGender`); no profiles → header null, both create links.
  - `Settings_parts`: `/profile/settings` with both profiles → `Účet #account`, `Výchozí profil #default-profile`, `Režim ducha #ghost-mode`; with one profile → no `#default-profile`; header = active profile.
  - `No_link_leaves_the_topic`: for every URI in the table, every href's first path segment equals the page's topic segment (`people`/`players`→people group, etc. — `/admin/orders` counts as orders).
- [ ] **Step 2: Run** `dotnet test tests/Zagejmi.Api.Tests -c Release --filter SidebarMenuTests` → compile errors / FAIL.
- [ ] **Step 3: Implement `SidebarMenu.For(SidebarContext)`.** Parse `Uri` into path, `gender`, `type`, `create` (`QueryHelpers.ParseQuery`). Topic from `SidebarStateService.SectionForPath(path)`, except path `/profile/settings` → settings group. Shown profile = `type` if the user has that profile, else `ActiveProfile` if they have it, else whichever exists. Avatar via `ImageUrls.For`. Fragment links are never active.
- [ ] **Step 4: Wire `Sidebar.razor`.** Inject `ActiveProfileService`; subscribe to its `Changed`; build `SidebarContext` from `SidebarStateService.CurrentUri`, auth/admin (existing code), `ActiveProfiles.View`, `ActiveProfiles.Active`; call `ActiveProfiles.LoadAsync(userId)` when signed in and `View` is null. Render the header (round 32px avatar or first-letter placeholder + name) above the links; links are plain `<a href>` with `aria-current="page"` and the active classes when `IsActive`; clicking closes the mobile sidebar. When `For` returns null render the aside empty and closed on mobile (keep the desktop column logic unchanged).
- [ ] **Step 5: Run tests** → PASS; build warning-free.
- [ ] **Step 6: Commit** `Sidebar: links within the page's topic, chosen from the URL`.

### Task 3: Pages drop the tabs the sidebar replaces

**Files:**
- Modify: `Components/Pages/People.razor`, `Services.razor`, `Orders.razor`, `Profile.razor`, `WalletPage.razor`
- Delete: `Components/Elements/DiscoveryTabs.razor` (move `AllTab` const to where `People`/`Services` need it, e.g. a `const` in `SidebarMenu`)

**Interfaces:**
- Consumes: query names and anchor ids from Task 2 (`gender`, `type`, `create`, `#services`, `#stats`, `#balance`, `#history`).

- [ ] **Step 1: Write the failing test** in `SidebarMenuTests`:

```csharp
[Fact]
public void Discovery_tabs_are_gone_from_the_pages()
{
    Assert.DoesNotContain(typeof(SidebarMenu).Assembly.GetTypes(), t => t.Name == "DiscoveryTabs");
}
```

- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Edit pages.**
  - People/Services: remove `<DiscoveryTabs …/>`; tab selection stays driven by `?gender`.
  - Orders: remove the "Moje / Mých služeb" tab row (L32–35); keep the `<h1>`.
  - WalletPage: `id="balance"` on the balance `<section>` (L39), `id="history"` on Historie (L91).
  - Profile: remove the profile switch row with the "+" button (~L68–87); add `[SupplyParameterFromQuery(Name = "type")]` and `(Name = "create")`; in `OnParametersSet` after load: valid `type` the user has → `SelectProfile(type)`; valid `create` type the user lacks → `OpenCreatePanel()` preselecting that type. `id="stats"` on the Statistiky block, `id="services"` on the player's Služby block. In `OnActiveProfileChanged`, when the URL's `type` differs from the new active profile, `Navigation.NavigateTo($"/profile?type={active}", replace: true)`. After creating a profile, navigate to `/profile?type={new}`.
- [ ] **Step 4: Run tests** → PASS; build warning-free.
- [ ] **Step 5: Commit** `Pages: tabs move to the sidebar, sections get anchors`.

### Task 4: Navbar without "Profil", with a user menu

**Files:**
- Create: `src/Zagejmi.Api/Services/NavbarMenu.cs`
- Modify: `src/Zagejmi.Api/Components/Layout/NavMenu.razor`
- Test: `tests/Zagejmi.Api.Tests/NavMenuTests.cs`

**Interfaces:**
- Produces:
  - `public static IReadOnlyList<SidebarLink> NavbarMenu.Items(bool isAuthenticated)` — Domů `/`, Hráči `/people`, Služby `/services`, + Objednávky `/orders`, Peněženka `/wallet` when signed in.
  - `public static IReadOnlyList<SidebarLink> NavbarMenu.UserMenu` — Profil `/profile`, Nastavení `/profile/settings` (Odhlásit stays the existing logout button).
  - `public static SidebarHeader NavbarMenu.Identity(UserProfilesView? profiles, ProfileType active, string? username)` — active profile's name/avatar; else the other existing profile; else `username` (or `"Účet"`) with `ImageUrl` null.

- [ ] **Step 1: Write the failing tests:** `Items(true)` hrefs equal `["/", "/people", "/services", "/orders", "/wallet"]` (no `/profile`); `Items(false)` equal the first three; every `UserMenu` href passes `PageExists` (make `PageExists` `internal static` in a shared `RouteCheck` test helper); `Identity` cases: active Player with both → player name; active Customer but only Player exists → player name; no profiles → username; null username → `"Účet"`.
- [ ] **Step 2: Run** → compile FAIL.
- [ ] **Step 3: Implement `NavbarMenu`**, then change `NavMenu.razor`: render `Items` instead of `Sections`/`UrlFor` (active by `SidebarStateService.SelectedPage` as today); replace the name `<span>` and logout icon with one button (avatar 32px or first-letter placeholder + `Identity.DisplayName`, visible from `sm`) that toggles a dropdown with `UserMenu` links and an `Odhlásit` button calling the existing `HandleLogout`. Dropdown closes on choosing, on Escape, and on a click outside (transparent full-screen button behind it, as `Sidebar` does). Subscribe to `ActiveProfileService.Changed`. Mobile menu panel: replace the name + logout block with `Identity` and the links Profil, Nastavení, Odhlásit. `ProfileSwitch` and `WalletBadge` stay where they are.
- [ ] **Step 4: Run tests** → PASS; existing `Nav_bar_links_point_at_their_pages` still passes; build warning-free.
- [ ] **Step 5: Commit** `Nav bar: user menu with Profil, Nastavení, Odhlásit; no Profil item`.

### Task 5: Whole check

- [ ] `dotnet test Zagejmi.slnx -c Release` → 0 failed.
- [ ] Run the app (`dotnet run --project src/Zagejmi.Api --launch-profile http` with the dev containers) and check in the browser, desktop and 375px mobile: every Review Focus line; `/profile/settings` saves default profile and toggles ghost mode; the user menu opens/closes; no page shows both sidebar and in-page tabs; `/`, `/login`, `/not-found` have no sidebar.
- [ ] Push `feat/ui-sidebar` (updates PR #47) — only after the user agrees.
