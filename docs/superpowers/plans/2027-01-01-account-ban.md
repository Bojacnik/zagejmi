# Account Ban Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An admin bans an account for good: everything personal goes away including written reviews, and the mailbox cannot register again.

**Architecture:** Storing the ban and deleting the user row is one transaction in `ZagejmiUsersContext`, so nobody can sign in from that
moment on. Cancelling orders, erasing (the existing `AccountEraser`) and deleting written reviews follow; the ban stays open until they succeed and
the hourly job repeats them. A later ban of a deleted account takes the same path without a user row.

**Tech Stack:** Blazor Server, EF Core (PostgreSQL), xUnit v3.

**Spec:** docs/superpowers/specs/2027-01-01-account-deletion-and-ban-design.md (part 2; part 1 is done in PR #65)

## Global Constraints
- Only an admin bans, never themselves or another admin. Every handler checks it, a hidden link is not enough.
- The reason is required, at most 500 characters. It goes to the user by email; a deleted account gets no email.
- A ban cannot be undone. Who, when and why is stored.
- Registration from a banned mailbox answers exactly like a taken address: code `User.AlreadyExists`, same text.
- A `Requested` payout is cancelled. A `Sending` payout blocks the ban until an admin finishes or refuses it.
- Goins of the account stay in the ledger. Nothing is paid out or credited to anybody else.
- Czech user-facing texts, informal; XML docs on public members; no build warnings; existing migrations are not edited.
- Emails, names, reasons and email fingerprints never appear in logs. Commits are English sentences.

## Decisions the spec leaves open
- The mailbox of a deleted account is known only from its bonus claim. Without one the ban works, but registration cannot be blocked; the page says so
  before confirming.
- The mailbox is blocked only when it was verified. Otherwise somebody could get a stranger's address blocked.
- A ban covers one account. Another account of the same person has to be banned separately.
- The reason email is sent once, after the ban is stored. When it fails, the ban stands and the admin sees that the email was not sent.
- The database keeps the admin's user ID, not the name.

## Review Focus
- The application stops right after the ban is stored: the user is signed out, and the job cancels the orders and deletes the reviews. (Task 3)
- The user deletes the account at the same moment as the admin bans it: the ban is stored and the reviews go away. (Task 2)
- The banned person registers with a plus-address or Gmail dots of the same mailbox: refused like a taken address. (Task 1)
- An admin starts sending a payout between opening the page and confirming the ban: the ban is refused. (Task 2)
- A reason containing HTML: the email shows it as text. (Task 2)

---

### Task 1: Store bans and block the mailbox
**Files:**
- Create: `src/Zagejmi.Domain/Auth/AccountBan.cs`, `src/Zagejmi.Application/Auth/Users/Abstractions/IAccountBanRepository.cs`,
  `src/Zagejmi.Infrastructure/Auth/Users/Records/AccountBanRecord.cs`, `.../Auth/Users/Repositories/AccountBanRepository.cs`, migration `AddAccountBans` (ZagejmiUsersContext)
- Modify: `ZagejmiUsersContext.cs`, `CreateUserHandler.cs`, `ZagejmiInfrastructureExtensions.cs`, test `Fakes.cs`
- Test: `tests/Zagejmi.Infrastructure.Tests/Users/AccountBanRepositoryTests.cs`, the existing registration tests

**Interfaces, produces:**
- `sealed record AccountBan(Guid UserId, Guid BannedBy, string Reason, DateTimeOffset BannedAt, bool BlocksEmail)` with `const int ReasonMaxLength = 500`
- `IAccountBanRepository.TryBanAsync(AccountBan ban, string? canonicalEmail, CancellationToken)` returns `AccountBan?`: the stored ban, or null when one exists.
  One transaction inserts the ban and deletes the user row, if there is one. The fingerprint comes from `canonicalEmail`; when it is null, from the
  bonus claim with this `UserId`. `BlocksEmail` of the result says whether a fingerprint was found.
- `GetAsync(Guid userId, CancellationToken)` returns `AccountBan?`; `IsEmailBannedAsync(string canonicalEmail, CancellationToken)` returns `bool`
- `CanBlockDeletedAsync(Guid userId, CancellationToken)` returns `bool`: a bonus claim exists
- `GetUnfinishedAsync(int take, CancellationToken)` returns `IReadOnlyList<Guid>`, oldest first; `FinishAsync(Guid userId, DateTimeOffset now, CancellationToken)`

Table `users."AccountBans"`: `UserId` (key), `EmailFingerprint` (nullable, indexed, not unique), `Reason`, `BannedBy`, `BannedAt`, `FinishedAt`. A readable
address in an old claim is turned into a fingerprint, never copied. Registration checks the ban **after** `IsUserNameOrEmailTakenAsync`: the row disappears in the
same commit as the ban appears, so one of the two checks always sees the account.

- [ ] **Step 1: Failing tests.**
  - `Ban_removes_the_user_and_blocks_the_mailbox`: ban `jana@gmail.com`; the user is gone, `IsEmailBannedAsync` is true for its canonical form, false for another, and
    no column contains `@`.
  - `Ban_of_a_deleted_account_takes_the_mailbox_from_the_claim`: claim stored, no user row; `BlocksEmail` is true. Repeat with an old readable claim. Without a claim it is false.
  - `Second_ban_changes_nothing`: returns null, the first reason stays.
  - `Unfinished_bans_are_listed_until_finished`.
  - `Banned_mailbox_cannot_register`: `ja.na+nova@gmail.com` gives the same code and message as a taken address; no user, no profile, no email.
- [ ] **Step 2: Run** the Application and Infrastructure tests. Expected: the new tests FAIL.
- [ ] **Step 3: Implement** and create the migration. Expected from `dotnet ef migrations has-pending-model-changes --context ZagejmiUsersContext`: no changes.
- [ ] **Step 4: Run** both projects. Expected: PASS. **Step 5: Commit** "Store account bans and refuse banned mailboxes".

### Task 2: Ban an account
**Files:**
- Create: `src/Zagejmi.Application/Auth/Users/BanUser/{BanUserCommand,BanUserHandler,BanCompleter}.cs`, `src/Zagejmi.Application/Orders/OpenOrderCanceller.cs`
- Modify: `DeleteUserHandler.cs` (uses `OpenOrderCanceller`), `IProfileEraser.cs`, `ProfileEraser.cs`, `Program.cs`, test `Fakes.cs`
- Test: `tests/Zagejmi.Application.Tests/AccountBanTests.cs`, `ProfileEraserTests.cs`

**Interfaces:**
- Consumes: Task 1, `AccountEraser.EraseAsync(Guid userId, CancellationToken)`, `AdminOptions.IsAdmin(User)`, `CanonicalEmail.For(string)`
- Produces: `record BanUserCommand(Guid AdminId, Guid UserId, string Reason)`; `BanUserHandler : IHandlerRequest<BanUserCommand, Result<BanOutcome>>`;
  `record BanOutcome(bool Completed, bool? EmailSent)` (`null` = deleted account, no email)
- `OpenOrderCanceller.CancelAsync(Guid userId)` returns `Task<bool>`: false when the other side changed an order at the same moment. Moved from `DeleteUserHandler`, behaviour unchanged.
- `IProfileEraser.DeleteWrittenReviewsAsync(Guid userId, CancellationToken)`: recommendations and service reviews whose author is the user's customer profile, also an erased one
- `BanCompleter.CompleteAsync(Guid userId)` returns `Task<bool>`: cancel orders (up to 3 tries), erase, delete written reviews, `FinishAsync`. Repeating it is harmless.

Order of checks, each with its own error: caller is an admin (`Admin.Required`, Forbidden); reason is not blank and not too long (`Ban.ReasonRequired`, `Ban.ReasonTooLong`);
the account or an erased profile exists (NotFound); not the caller (`Ban.Self`); not an admin (`Ban.Admin`); no payout in `Sending` (`Ban.PayoutInProgress`,
"Výplata tohoto účtu se právě posílá. Nejdřív ji dokonči nebo zamítni."); not banned yet (`Ban.AlreadyBanned`). After `TryBanAsync` nothing is cancellable, and a failure of the
completer or the email is logged and reported in `BanOutcome`, never as a failed ban.

Email: subject "Účet na Zagejmi je zablokovaný", says that the account and its content were removed, orders in progress were cancelled and a new account cannot be created, and gives the
reason HTML-encoded. Line breaks in the reason are kept.

- [ ] **Step 1: Failing tests.**
  - `Only_an_admin_bans`, `Admin_cannot_ban_themselves_or_another_admin`, `Reason_is_required`: right code, user stays, no email.
  - `Ban_removes_the_account_with_written_reviews`: user gone, profile erased, `DeleteWrittenReviewsAsync` called, open order cancelled and refunded, ban finished, email contains the reason.
  - `Goins_of_a_banned_account_stay`: 250 paid and 900 earnings; balances are unchanged and no ledger transaction is added.
  - `Requested_payout_is_cancelled_and_a_started_one_blocks_the_ban`.
  - `Deleted_account_can_be_banned_later`: no user row; reviews go, `EmailSent` is null, nothing is sent.
  - `Account_deleted_during_the_ban_is_banned_anyway`: the user row disappears right before `TryBanAsync`; the result is a success.
  - `Second_ban_is_refused`. `Failing_email_does_not_undo_the_ban`: `EmailSent` is false. `Failing_eraser_leaves_the_ban_open`: `Completed` is false.
  - `Reason_with_html_is_shown_as_text`: `<b>x</b>` arrives as `&lt;b&gt;x&lt;/b&gt;`.
  - PostgreSQL, `Written_reviews_of_an_erased_profile_are_deleted`: erase first, then delete; the reviewed player's average and count change, a review by somebody else stays.
- [ ] **Step 2: Run.** Expected: the new tests FAIL.
- [ ] **Step 3: Move** `OpenOrderCanceller` first and run the Application tests. Expected: the old tests PASS. Then implement the rest.
- [ ] **Step 4: Run** Application and Infrastructure. Expected: PASS. **Step 5: Commit** "Ban an account and delete everything it wrote".

### Task 3: Finish interrupted bans
**Files:**
- Create: `src/Zagejmi.Application/Auth/Users/BanUser/FinishBansHandler.cs`
- Modify: `AccountErasureService.cs` (one more step, before the erasing), `Program.cs`
- Test: `AccountBanTests.cs`

**Interfaces:** consumes `GetUnfinishedAsync`, `BanCompleter`; produces `FinishBansHandler.Handle(CancellationToken)` returning how many bans it finished.

- [ ] **Step 1: Failing tests.** `Job_finishes_an_interrupted_ban`: ban stored, order open, profile full; afterwards the order is cancelled, the profile is erased, the reviews are gone and a second
  run returns 0. `One_failing_ban_does_not_stop_the_others`. `Job_stops_when_nothing_works`: a batch of failures ends the run.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement** like `EraseAbandonedAccountsHandler`, batch of 50, logging only user IDs.
- [ ] **Step 4: Run.** Expected: PASS. **Step 5: Commit** "Finish interrupted bans in the background".

### Task 4: Find an account
**Files:**
- Create: `src/Zagejmi.Application/Auth/Users/BanUser/{FindAccountsHandler,GetBanPreviewHandler,BanPreview}.cs`
- Modify: `IProfileRepository` + `ProfileRepository`, `IProfileEraser` + `ProfileEraser`, `Program.cs`, test `Fakes.cs`
- Test: `tests/Zagejmi.Application.Tests/FindAccountsTests.cs`, `tests/Zagejmi.Infrastructure.Tests/Profiles/ProfileRepositoryTests.cs` (or the existing file for that repository)

**Interfaces, produces:**
- `FindAccountsHandler : IHandlerRequest<FindAccountsQuery, Result<IReadOnlyList<FoundAccount>>>`, `record FindAccountsQuery(Guid AdminId, string Text)`,
  `record FoundAccount(Guid UserId, string Name, string? Email, bool IsDeleted)`
- `GetBanPreviewHandler : IHandlerRequest<GetBanPreviewQuery, Result<BanPreview>>`, `record GetBanPreviewQuery(Guid AdminId, Guid UserId)`
- `record BanPreview(FoundAccount Account, AccountDeletionSummary Losses, int WrittenReviews, bool CanBlockEmail, bool PayoutInProgress, AccountBan? Ban, string? Refusal)`;
  `Refusal` explains why this account cannot be banned (self, admin)
- `IProfileRepository.GetOwnersByDisplayNameAsync(string displayName, CancellationToken)`: distinct user IDs, customer and player names, case-insensitive
- `IProfileEraser.CountWrittenReviewsAsync(Guid userId, CancellationToken)`

The text is matched exactly: user name or email, a profile's display name, or the last ID in the text taken as a profile ID. The last one makes a pasted `/players/{id}` link of a deleted player work.
The existing `GetOwnerUserIdAsync` does that, it answers for an erased profile too. A deleted account is shown as "Smazaný účet" with the last 8 characters of its user ID.

- [ ] **Step 1: Failing tests.** `Finds_by_user_name_email_and_display_name` (same account only once), `Finds_a_deleted_account_by_its_link`, `Unknown_text_finds_nothing`,
  `Only_an_admin_searches` (both handlers), `Preview_shows_losses_and_reviews`, `Preview_says_when_the_mailbox_is_unknown`, `Preview_of_a_banned_account_shows_the_ban`. Both new queries on PostgreSQL.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement.** Losses come from `AccountDeletionCheck`.
- [ ] **Step 4: Run.** Expected: PASS. **Step 5: Commit** "Let admins find an account and see what a ban removes".

### Task 5: The admin page
**Files:**
- Create: `src/Zagejmi.Api/Components/Pages/AdminUsers.razor`, `src/Zagejmi.Api/Components/Elements/AdminBanLink.razor`
- Modify: `SidebarMenu.cs`, `SidebarStateService.cs` (`admin/users` belongs to "Orders"), `OrderCard.razor`, `PlayerPage.razor`, `PlayerReviews.razor`, `ServiceReviewsList.razor`, `README.md`, `PRODUCT_BLUEPRINT.md` (AUTH-005), `deploy/README.md`
- Test: `tests/Zagejmi.Api.Tests/SidebarMenuTests.cs`

Page `/admin/users`, built like `AdminPayouts.razor`, link "Uživatelé" in the admin part of the sidebar:

```
Uživatelé
Jméno, e-mail nebo odkaz na profil [..................] [Hledat]

jana · jana@example.test
 • Zrušíme otevřené objednávky (1) a Goiny vrátíme zákazníkovi.
 • Na účtu zůstane zmrazeno: 250 koupených Goinů, výdělek 900 Goinů.
 • Smažeme profily, služby, fotky a napsané recenze (3).
 • Z e-mailu účtu už nepůjde vytvořit nový účet.
Důvod (uživatel ho dostane e-mailem) [..................]
[Zakázat účet]  ->  Zákaz nejde vrátit. [Ano, zakázat natrvalo] [Zpět]
```

- `/admin/users?profile={profileId}` opens the preview directly. `AdminBanLink ProfileId` renders "Zakázat účet" with this address, only for admins; it is on the player page, at the author of each
  recommendation and review, and at both parties of an order in the admin view.
- A deleted account: the reason label says "Důvod (uloží se jen u nás)". Unknown mailbox: "E-mail smazaného účtu neznáme, nová registrace zablokovat nejde."
- A payout in progress shows the text of `Ban.PayoutInProgress` with a link to `/admin/payouts` instead of the form. A banned account shows when and why instead of the form.
- After the ban: "Účet je zakázaný." and, when it applies, "E-mail s důvodem se nepodařilo odeslat." or "Zbytek se dokončí na pozadí do hodiny."
- Leaving the page does not stop a started ban.

- [ ] **Step 1: Failing test:** the admin sidebar has `/admin/users`, a normal user's does not. **Step 2: Run**, expected: FAIL.
- [ ] **Step 3: Implement** page, links and docs. Blueprint: bans become `EXISTING`. `deploy/README.md`: after restoring a backup, bans made after the dump have to be repeated, and changing
  `PASSWORD_PEPPER` also unblocks banned mailboxes.
- [ ] **Step 4: Live check** on an empty database: ban a player with an order, earnings and a written review; the open tab signs out, the review disappears and the average changes; registration from the
  same mailbox with a plus-address is refused; ban a deleted customer from a review link; a non-admin gets "Tahle stránka je jen pro administrátory."; phone width 390.
- [ ] **Step 5: Run** all four test projects. Expected: PASS, no warnings. **Step 6: Commit** "Add the admin page for banning accounts".

## Out of scope
Temporary bans, appeals, reporting users, a list of bans, returning money, and matching other accounts of the same person.
