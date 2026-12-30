# Player Payouts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A player asks for a bank payout of their earnings and an admin sends it by hand, in Development only.

**Architecture:** `wallets.Payouts` holds each request with a version column. Every change is saved together with its ledger
transaction, the same way as `TopUpRepository.SaveAsync`. A background job sends the emails.

**Tech Stack:** Blazor Server, EF Core (PostgreSQL), ASP.NET Core Data Protection, xUnit v3.

**Spec:** docs/superpowers/specs/2026-12-30-player-payouts-design.md

## Global Constraints
- 1 Goin = 1 CZK, no fee; minimum 500; hold 14 days; one open request per player; available in Development only.
- Account number and holder name never appear in logs, emails or unencrypted columns.
- Czech user-facing texts, informal; XML docs on public members; no build warnings; existing migrations are not edited.
- Commits are English sentences.

## Review Focus
- Two requests at the same moment (two tabs): one is stored, the Goins leave once. (Task 2)
- The player cancels while the admin starts paying: exactly one wins. (Task 2)
- "Odesláno" is clicked twice: the second click fails, no second ledger movement or email. (Tasks 3, 4)
- The encryption key is gone: the admin page still loads and the request can be rejected. (Task 5)
- An account number with spaces around it, or without a prefix: accepted; a wrong check digit: refused. (Task 1)

### Task 1: Domain
**Files:**
- Create: `src/Zagejmi.Domain/Wallets/{Payout,PayoutStatus,BankAccountNumber,PlayerEarning}.cs`
- Modify: `src/Zagejmi.Domain/Wallets/{LedgerTransaction,LedgerTransactionType}.cs`
- Test: `tests/Zagejmi.Domain.Tests/Wallets/PayoutTests.cs`, `BankAccountNumberTests.cs`

**Interfaces, produces:**
- `enum PayoutStatus { Requested, Sending, Paid, Rejected, Cancelled }`
- `record PlayerEarning(DateTimeOffset At, long Goins, long FromBonus)`
- `record Payout`: `Id, PlayerProfileId, Goins, FromBonus, CreatedAt, Status, Number` (long, set by the database),
  `ProtectedAccount` (string?), `AccountEnding` (string), `RejectReason?`, `ClosedAt?`, `HandledByUserId?`,
  `NotifiedStatus?` (PayoutStatus?), `Version`; constants `MinGoins = 500`, `RejectReasonMaxLength = 500`; `static readonly TimeSpan Hold` = 14 days;
  `bool IsOpen` (Requested or Sending)
- `Payout StartSending(Guid adminUserId)`, `Payout MarkPaid(Guid adminUserId, DateTimeOffset now)`,
  `(Payout, LedgerTransaction) Reject(Guid adminUserId, string reason, Account earnings, DateTimeOffset now)`,
  `(Payout, LedgerTransaction) Cancel(Account earnings, DateTimeOffset now)`; a wrong state throws `InvalidOperationException`;
  Reject and Cancel clear `ProtectedAccount`
- `static long Payout.Available(long balance, IReadOnlyList<PlayerEarning> earnings, DateTimeOffset now)`
- `static long Payout.BonusShare(IReadOnlyList<PlayerEarning> oldestFirst, long alreadyPaid, long goins)`
- `LedgerTransaction.Payout(Guid payoutId, long goins, Account earnings, DateTimeOffset now)` and `PayoutReturn(...)` with the
  same parameters; new types `Payout`, `PayoutReturn`; key `payout:{id}`; earnings against `SystemAccounts.PayoutClearingId`
- `static bool BankAccountNumber.TryParse(string? text, out BankAccountNumber? number)`; `ToString()` gives the canonical form, `Ending` the last 4 digits of the number

- [ ] **Step 1: Failing tests** with these assertions:
```csharp
// Available: balance 1240, 340 earned 13 days ago, 900 earned exactly 14 days ago
Assert.Equal(900, Payout.Available(1240, earnings, now));
Assert.Equal(0, Payout.Available(100, [new(now, 340, 0)], now));
// BonusShare: orders (135, 45 from bonus), (500, 0), (90, 40)
Assert.Equal(45, Payout.BonusShare(earned, 0, 600));
Assert.Equal(0, Payout.BonusShare(earned, 135, 500));
Assert.Equal(20, Payout.BonusShare(earned, 635, 20));
// Accounts
Assert.True(BankAccountNumber.TryParse(" 19-2000145399/0800 ", out var a)); Assert.Equal("5399", a!.Ending);
Assert.True(BankAccountNumber.TryParse("2000145399/0800", out _));
Assert.False(BankAccountNumber.TryParse("2000145398/0800", out _));
Assert.False(BankAccountNumber.TryParse("0/0800", out _));
```
  Also: Cancel in `Sending` throws; Reject from `Requested` and `Sending` returns all Goins; MarkPaid from `Requested` throws.
- [ ] **Step 2: Run** `dotnet build Zagejmi.slnx -v q`; expected: missing types.
- [ ] **Step 3: Implement.** Check digit: digits weighted from the right by 1, 2, 4, 8, 5, 10, 9, 7, 3, 6, sum divisible by 11,
  for the prefix (up to 6 digits) and the number (2 to 10 digits) separately. BonusShare walks the earnings in order, skips
  `alreadyPaid` Goins, and inside one order counts the bonus Goins before the paid ones.
- [ ] **Step 4: Run** the Domain tests; expected: all pass. **Step 5: Commit** "Add player payouts to the domain".

### Task 2: Storage
**Files:**
- Create: `src/Zagejmi.Application/Wallets/Payouts/{IPayoutRepository,PayoutWriteOutcome}.cs`,
  `src/Zagejmi.Infrastructure/Wallets/Records/PayoutRecord.cs`, `.../Repositories/PayoutRepository.cs`, migration `AddPayouts`
- Modify: `WalletsContext.cs`, `ZagejmiInfrastructureExtensions.cs`
- Test: `tests/Zagejmi.Infrastructure.Tests/Wallets/PayoutRepositoryTests.cs`

**Interfaces, produces** (`IPayoutRepository`, every method also takes a `CancellationToken`):
- `enum PayoutWriteOutcome { Saved, Changed, AlreadyOpen, InsufficientFunds }`
- `Task<PayoutWriteOutcome> AddAsync(Payout payout, LedgerTransaction money)`
- `Task<PayoutWriteOutcome> SaveAsync(Payout payout, LedgerTransaction? money)`
- `Task<Payout?> GetAsync(Guid id)`; `Task<IReadOnlyList<Payout>> GetForPlayerAsync(Guid playerProfileId, int take)` newest first
- `Task<IReadOnlyList<Payout>> GetOpenAsync()` oldest first; `Task<IReadOnlyList<Payout>> GetToNotifyAsync(int take)`
- `Task<long> GetPaidTotalAsync(Guid playerProfileId)`; `Task<IReadOnlyList<PlayerEarning>> GetEarningsAsync(Guid playerProfileId)` oldest first

- [ ] **Step 1: Failing tests:** `AddAsync_TwoAtOnce_StoresOne` (`Saved` and `AlreadyOpen`, balance reduced once),
  `AddAsync_MoreThanBalance_StoresNothing` (`InsufficientFunds`), `SaveAsync_CancelAgainstStart_OneWins` (`Saved` and `Changed`),
  `SaveAsync_Reject_ReturnsGoins`, `Number_IsUniqueAndGrows`, and `GetEarnings_MixedOrder_ReportsBonusPart`
  (order 150 with 50 bonus and fee 15: `Goins` 135, `FromBonus` 35).
- [ ] **Step 2: Run**, expected: missing types.
- [ ] **Step 3: Implement** after the pattern of `TopUpRepository`: save the row first, then the ledger, one database transaction.
  Partial unique index on `PlayerProfileId` where the status is `Requested` or `Sending`; its violation is `AlreadyOpen`.
  `Number` is an identity column. Check `Goins >= 500`. `FromBonus` of an earning is the negated paid `PromoBudget` entry of its
  `OrderPayout` transaction. `GetToNotifyAsync`: status `Requested`, `Paid` or `Rejected` and different from `NotifiedStatus`.
- [ ] **Step 4: Run** the Infrastructure tests with `ZAGEJMI_TEST_POSTGRES` set; expected: all pass. **Step 5: Commit** "Store player payouts".

### Task 3: Use cases
**Files:**
- Create in `src/Zagejmi.Application/Wallets/Payouts/`: `RequestPayoutHandler`, `CancelPayoutHandler`, `GetPayoutsHandler`,
  `GetOpenPayoutsHandler`, `DecidePayoutHandler`, `PayoutErrors`, `PayoutAccess`, `IPayoutAccountProtector`
- Create: `src/Zagejmi.Infrastructure/Wallets/PayoutAccountProtector.cs`
- Modify: `DeleteUserHandler`, `DeleteUserCommand`, `DeleteUserRequest`, `UserController`, `Program.cs`
- Test: `tests/Zagejmi.Application.Tests/PayoutTests.cs`, `PayoutFakes.cs`; `tests/Zagejmi.Infrastructure.Tests/Wallets/PayoutAccountProtectorTests.cs`

**Interfaces, produces:**
- `record PayoutAccess(bool IsAvailable)`, registered with `Environment.IsDevelopment()`
- `record PayoutAccount(string Holder, string Number)`; `IPayoutAccountProtector`: `string Protect(PayoutAccount)`, `PayoutAccount? Unprotect(string)` (null when unreadable)
- `RequestPayoutCommand(Guid UserId, long Goins, string Holder, string AccountNumber, string Password, bool IsAdult)` gives `Result`
- `CancelPayoutCommand(Guid UserId, Guid PayoutId)` gives `Result`
- `GetPayoutsHandler.Handle(Guid userId)` gives `Result<PayoutsView>`; `PayoutsView(long Balance, long Available, Payout? Open, IReadOnlyList<Payout> Closed)`
- `GetOpenPayoutsHandler.Handle(Guid adminUserId)` gives `Result<IReadOnlyList<AdminPayoutView>>`; `AdminPayoutView(Payout Payout, string PlayerName, PayoutAccount? Account)`, account only in `Sending`
- `enum PayoutDecision { StartSending, MarkPaid, Reject }`; `DecidePayoutCommand(Guid AdminUserId, Guid PayoutId, PayoutDecision Decision, string? Reason)` gives `Result`
- `DeleteUserCommand.ForfeitEarnings` and `DeleteUserRequest(string Password, bool ForfeitEarnings = false)`

- [ ] **Step 1: Failing tests:** a request is refused, with nothing stored, when: unavailable, ghost mode, wrong password, not adult,
  499 Goins, more than available, bad account, empty holder or one over 100 characters, already open. Success stores
  `FromBonus` and an encrypted account. Someone else's payout: not found. Decisions: non-admin forbidden, own payout refused, reject without
  a reason refused, second `MarkPaid` refused. Deletion: open payout refused; earnings refused without `ForfeitEarnings`, allowed with it.
  Protector: round trip; output does not contain the number; garbage input gives null.
- [ ] **Step 2: Run**, expected: missing types.
- [ ] **Step 3: Implement.** Check the password last, through `AuthRateLimiter.TryLogin` as `DeleteUserHandler` does. In
  `DeleteUserHandler` make the payout checks before any order is cancelled. The protector uses `IDataProtectionProvider` with the
  purpose `Zagejmi.Payouts.Account` and JSON. Cancelling and deciding stay possible when payouts are unavailable.
- [ ] **Step 4: Run** the Application and Infrastructure tests; expected: all pass. **Step 5: Commit** "Let players ask for a payout and admins decide it".

### Task 4: Emails
**Files:**
- Create: `src/Zagejmi.Application/Wallets/Payouts/NotifyPayoutsHandler.cs`, `src/Zagejmi.Infrastructure/Wallets/PayoutNoticeService.cs`
- Modify: `Program.cs`, `ZagejmiInfrastructureExtensions.cs`
- Test: `tests/Zagejmi.Application.Tests/PayoutNoticeTests.cs`

**Interfaces:** consumes `GetToNotifyAsync` and `SaveAsync`; produces `NotifyPayoutsHandler.Handle(CancellationToken)`, run every minute.

- [ ] **Step 1: Failing tests:** a new request writes to every admin with a link to `/admin/payouts`; `Paid` and `Rejected` write to the
  player, the latter with the HTML-encoded reason; a second run sends nothing; a failing address does not stop the other payouts and
  is tried again; a deleted player is skipped and marked as notified; no email contains the account number or its ending.
- [ ] **Step 2: Run**, expected: missing type. **Step 3: Implement** after `ProcessTopUpsHandler.ReportDebtsAsync` and `TopUpService`;
  save `NotifiedStatus` with `CancellationToken.None`. Subjects: "Nová žádost o výplatu", "Výplata odeslána", "Výplata zamítnuta".
- [ ] **Step 4: Run** the Application tests; expected: all pass. **Step 5: Commit** "Email admins and players about payouts".

### Task 5: Pages and docs
**Files:**
- Create: `src/Zagejmi.Api/Components/Elements/PayoutPanel.razor`, `src/Zagejmi.Api/Components/Pages/AdminPayouts.razor`
- Modify: `WalletPage.razor` (the panel replaces the "Výdělky" text), `SidebarMenu.cs` ("Výplaty hráčům"), `SidebarStateService.cs`,
  `README.md`, `docs/product/PRODUCT_BLUEPRINT.md`
- Test: `tests/Zagejmi.Api.Tests/SidebarMenuTests.cs`

- [ ] **Step 1: Failing test:** the admin sidebar has `/admin/payouts`, a normal user's does not. **Step 2: Run**, expected: FAIL.
- [ ] **Step 3: Implement.** Follow `AdminOrders.razor` for loading, confirming and errors. After every action reload the list and call
  `WalletStateService.RefreshAsync`. An unreadable account shows "Údaje o účtu nejdou přečíst, žádost zamítni." and hides "Odesláno".
- [ ] **Step 4: Check in the running app** on a copy of the database, desktop and phone width: request, cancel, request again, start,
  cancel no longer offered, sent; reject with a reason; an unreadable account; the page outside Development says payouts are being prepared.
- [ ] **Step 5: Run all four test projects**, expected: all pass and no build warnings. Update the docs (PAY-002, sections 17 and 18).
  **Commit** "Show payouts in the wallet and to admins".
