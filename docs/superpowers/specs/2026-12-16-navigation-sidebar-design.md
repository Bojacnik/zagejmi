# Navigation: navbar between pages, sidebar within a page — design

## Intent

Two navigation levels, each with one job, so the user never sees the same links in two menus:

- **Navbar** switches between the main pages.
- **Sidebar** switches within the current page's topic: either parts of the page, or other content of the same
  topic (e.g. profile → settings). It never links to another topic.

Decided by the owner (2026-12-16):

- The navbar no longer has a "Profil" item.
- Clicking the user's name or avatar in the navbar opens a small menu: **Profil**, **Nastavení**, **Odhlásit**.
  Only that menu leads to the profile and to settings.
- On the profile pages the sidebar shows the profile name with a small avatar at the top.
- The navbar keeps the Zákazník/Hráč switch (`ProfileSwitch`: it sets who you act as across the whole site, while
  the sidebar profile links only pick what `/profile` shows) and the Goin balance (`WalletBadge`).
- The user-menu button shows the **active profile's** avatar and display name (follows `ActiveProfileService.Changed`);
  with no profile it falls back to the account username and a placeholder avatar.
- Approach **B**: one central sidebar definition, chosen by the URL (extend today's `SidebarMenu`), not pages
  filling the sidebar themselves.

## Goals

- Navbar items: Domů, Hráči, Služby, Objednávky (signed in), Peněženka (signed in). Logo → `/`.
- Navbar right side when signed in: profile switch, Goin balance, then avatar + name as one button that opens the user menu
  (Profil → `/profile`, Nastavení → `/profile/settings`, Odhlásit → existing logout). Signed out: Přihlásit se,
  Registrovat (unchanged).
- New page `/profile/settings` holding the blocks that are settings today on `/profile`: **Účet** (username,
  e-mail, user id, sign-in type), **Výchozí profil** (only with more than one profile), **Režim ducha**.
  They are removed from `/profile`.
- Sidebar per page (all links, all derived from the URL):

  | Page | Sidebar title / header | Links |
  |------|------------------------|-------|
  | `/profile` | avatar + display name of the **shown** profile (`?type` if the user has that profile, else `ActiveProfileService.Active`; data from `ActiveProfileService.View`) | one link per existing profile (Hráč / Zákazník) → `/profile?type=Player` / `?type=Customer`; **+ Vytvořit profil hráče/zákazníka** when one is missing (opens today's create panel, e.g. `/profile?create=Player`); Moje služby → `#services` (player profile only); Statistiky → `#stats` (customer profile only — the block exists only there) |
  | `/profile/settings` | same header | Účet `#account`, Výchozí profil `#default-profile` (only >1 profile), Režim ducha `#ghost-mode` |
  | `/people`, `/players/{id}` | Hráči | Přehled `/people`, Hráčky `?gender=Women`, Hráči `?gender=Men`, Ostatní `?gender=Others`, Všichni `?gender=All` |
  | `/services`, `/services/players/{id}` | Služby | same five, base `/services` |
  | `/orders`, `/orders/incoming` | Objednávky | Moje objednávky, Objednávky mých služeb, + Nahlášené objednávky `/admin/orders` for admins |
  | `/admin/orders` | Objednávky | same as above |
  | `/wallet` | Peněženka | Zůstatek `#balance`, Historie `#history` (no bonus link: whether that block shows is page data the URL cannot know) |
  | `/`, `/login`, `/register`, `/not-found`, `/verify-email`, anything else | — | no sidebar |

- The in-page tab rows that the sidebar now replaces are removed (People/Services `DiscoveryTabs`, Orders
  "Moje / Mých služeb" tabs, the profile switch row with its "+" button on `/profile`), so no tabs appear twice.
  The "+" moves to the sidebar as "Vytvořit profil …", which also replaces the old "Stát se hráčem" link. The active sidebar link is highlighted, including the
  query (`?gender=Women` active only on that tab).
- `/profile?type=Player|Customer` selects that profile (and sets it active in `ActiveProfileService`, as clicking
  the in-page switch does today); without `type` the page behaves as today.
- Mobile: the sidebar stays the slide-out panel it is today; the navbar's mobile menu lists the main pages and,
  for a signed-in user, Profil, Nastavení, Odhlásit at the bottom (where the name and logout are today).

## Non-goals

- No visual redesign of the pages' content beyond moving the blocks above.
- No new settings (password change, e-mail change, notifications…): the settings page only holds what exists.
- Real profile statistics stay out of scope (the stats block keeps its sample values).

## Anti-goals

- A sidebar link that points to another topic (that is what the navbar is for).
- The same navigation shown twice on one screen (sidebar + in-page tabs, or navbar "Profil" + user menu).
- A sidebar link to a route that does not exist (today's `SidebarMenuTests` route check must keep holding).

## Approaches

- **A — each page fills the sidebar itself** (`SectionOutlet`/`SectionContent`). Has page state for free
  (tab counts, selected profile), but sidebar logic is spread over pages.
- **B — one central definition chosen by the URL** (chosen by the owner). Everything in one place and unit-
  testable; the profile header comes from `ActiveProfileService` (it already holds `View.Customer/Player`
  with `DisplayName` and `ImageId`, and raises `Changed`). Cost: the tab counts shown in the in-page tabs today
  are not shown in the sidebar.
- A hybrid (central list + page-supplied header) was dropped: it has the downsides of both.

## Constraints

- Blazor Server, Tailwind 4, existing components; Czech UI copy.
- The sidebar must update on navigation (URL change, including query and fragment) and on
  `ActiveProfileService.Changed` / auth changes.
- Admin link visibility stays a hint only; `/admin/orders` keeps its own check.
- Existing tests (`SidebarMenuTests`, `NavMenuTests`, `NotFoundPageTests`) are updated, not deleted, and the
  route-existence check covers the new links.

## Rulings after the builder check (my calls)

- Ghost mode: the header and highlighted link follow the profile the page shows (`?type`), not the active one;
  `ActiveProfileService.View` has both profiles, so the URL is enough.
- Statistiky appears only for the customer profile; no stats block is added to the player profile (no redesign).
- The wallet sidebar drops "Platnost bonusů" rather than giving the sidebar wallet data (keeps B URL-only).

## Left to the builder (my calls, owner may override)

- Exact markup/styling of the user menu (dropdown under the name; closes on outside click, Escape, and after
  choosing).
- Anchor ids (`#services`, `#stats`, `#account`, `#default-profile`, `#ghost-mode`, `#balance`, `#bonuses`,
  `#history`).
- How `SidebarMenu.For` gets the path + query + auth/admin + active-profile data (one input record is fine).
- Fallback avatar when the profile has no image (initial letter or the site logo).
