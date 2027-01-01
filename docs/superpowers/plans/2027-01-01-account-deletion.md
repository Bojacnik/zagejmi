# Account Deletion Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A user deletes their account on the settings page, sees beforehand what they lose, and their personal data really goes away.

**Architecture:** `DeleteUserHandler` cancels orders and removes the user as today. Then `AccountEraser` empties the profile rows but
keeps their IDs, because reviews, orders and a later ban refer to them. A background job erases every profile without an owner, so it also
finishes interrupted deletions and cleans up accounts deleted before this change.

**Tech Stack:** Blazor Server, EF Core (PostgreSQL), MinIO, xUnit v3.

**Spec:** docs/superpowers/specs/2027-01-01-account-deletion-and-ban-design.md (part 1 only; part 2, bans, gets its own plan)

## Global Constraints
- Deletion is immediate and needs the password. Losing paid Goins or earnings needs an explicit confirmation, in the page and in the API.
- Written reviews stay, signed "Smazaný účet". Received reviews, services, description, pictures and subscriptions are deleted.
- Orders, ledger, top-ups and the account of a paid payout stay. A picture stays only while somebody else uses the same file.
- Czech user-facing texts, informal; XML docs on public members; no build warnings; existing migrations are not edited.
- Emails, names and email hashes never appear in logs. Commits are English sentences.

## Review Focus
- The application stops between removing the user and erasing the profiles: the job finishes it, nothing stays public. (Task 3)
- Two people uploaded the same picture: deleting one account leaves the other's picture. (Task 2)
- A registration is running (user row stored, profile not yet, or the reverse): the job must not erase it. (Task 3)
- The user is signed in on a second device or tab: it stops working there, also in an open Blazor page. (Task 4)
- Somebody deletes the account and registers again with the same mailbox: no second bonus, also for claims stored before. (Task 5)

---

### Task 1: What the user loses
**Files:**
- Create: `src/Zagejmi.Application/Auth/Users/DeleteUser/{AccountDeletionSummary,AccountDeletionCheck,GetAccountDeletionHandler}.cs`
- Modify: `DeleteUserHandler.cs`, `DeleteUserCommand.cs`, `src/Zagejmi.Api/Models/DeleteUserRequest.cs`, `UserController.cs`,
  `IOrderRepository` + `OrderRepository` (`GetUnpaidAsync` is replaced), `ITopUpRepository` + `TopUpRepository`
- Test: `tests/Zagejmi.Application.Tests/AccountDeletionTests.cs`, `PayoutTests.cs`, `OrderHandlerTests.cs`, `OrderRepositoryTests.cs`, `TopUpRepositoryTests.cs`

**Interfaces, produces:**
- `record AccountDeletionSummary(int OpenOrders, long PaidGoins, long BonusGoins, long Earnings, long PendingGoins, bool HasOpenPayout)`
  with `bool LosesGoins => PaidGoins + Earnings + PendingGoins > 0`
- `AccountDeletionCheck.GetAsync(Guid userId, CancellationToken)` returns the summary; the page and the deletion both use it
- `GetAccountDeletionHandler : IHandlerRequest<Guid, Result<AccountDeletionSummary>>`
- `DeleteUserCommand.ForfeitEarnings` and the request field are renamed to `ForfeitGoins`; error code `User.UnpaidEarnings` becomes `User.LosesGoins`
- `IOrderRepository.GetUnsettledAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken)`: Finished and Disputed orders on either side
- `ITopUpRepository.GetOpenTotalAsync(Guid customerProfileId, CancellationToken)`: Goins of top-ups that may still be credited

Rules: `PaidGoins` = balance of `CustomerPaid` plus the paid part of the escrow of the user's own Pending and Active orders (deleting
refunds them). `Earnings` = balance of `PlayerEarnings`. `PendingGoins` = player share of unsettled orders as a player, paid escrow of Disputed orders as
a customer, and open top-ups. `BonusGoins` is only shown.

- [ ] **Step 1: Failing tests.** Names and assertions:
  - `Customer_with_paid_goins_has_to_confirm`: 250 paid; `Delete(forfeit: false)` gives `User.LosesGoins` and the user stays; `true` succeeds.
  - `Refund_of_an_open_order_counts_as_lost`: 200 paid, one order for 50 pending; `PaidGoins == 200`, `OpenOrders == 1`.
  - `Bonus_alone_needs_no_confirmation`: 50 bonus; `LosesGoins` is false and deletion succeeds.
  - `Open_top_up_and_disputed_order_count_as_pending`: top-up 100 open, disputed order paid with 50; `PendingGoins == 150`.
  - Repository tests on PostgreSQL for both new queries, including a foreign order and a finished top-up that must not count.
- [ ] **Step 2: Run** the Application and Infrastructure tests. Expected: the new tests FAIL.
- [ ] **Step 3: Implement.** The message lists only amounts above zero and ends "Smazáním účtu o to přijdeš, potvrď to prosím."
- [ ] **Step 4: Run** both projects. Expected: PASS. **Step 5: Commit** "Tell users which Goins they lose before deleting an account".

### Task 2: Erase the profiles
**Files:**
- Create: `src/Zagejmi.Application/Auth/Users/DeleteUser/AccountEraser.cs`, `src/Zagejmi.Application/Profiles/Abstractions/IProfileEraser.cs`,
  `src/Zagejmi.Infrastructure/Profiles/Repositories/ProfileEraser.cs`, migration `AddProfileErasedAt` (ProfilesContext)
- Modify: `CustomerProfileRecord`, `PlayerProfileRecord` (`DateTimeOffset? ErasedAt`), `ProfileRepository.GetProfileCardsAsync`,
  `PlayerReviewRepository`, `ServiceReviewRepository`, `ProfileCard.cs`, `DeleteUserHandler.cs`
- Test: `tests/Zagejmi.Infrastructure.Tests/Profiles/ProfileEraserTests.cs`, `AccountDeletionTests.cs`

**Interfaces, produces:**
- `IProfileEraser.EraseAsync(Guid userId, DateTimeOffset now, CancellationToken)` returns `IReadOnlyList<Guid>`: IDs of pictures no profile or service uses any more
- `IProfileEraser.GetAbandonedUserIdsAsync(DateTimeOffset createdBefore, int take, CancellationToken)`: owners without a user row whose profile has `ErasedAt == null`
- `AccountEraser.EraseAsync(Guid userId, CancellationToken)`: profiles, then picture files, then messages of closed orders
- `const string ProfileCard.DeletedName = "Smazaný účet"`

Erasing happens in one transaction: delete services, subscriptions on both sides and received reviews; set description and pictures to null and
`ErasedAt`; set `DisplayName` to the profile ID, because the column is unique and the old name must become free. Every read of a name maps
`ErasedAt != null` to `DeletedName`. A picture that cannot be deleted from storage is logged by ID and must not fail the deletion. Delete its row only after the file.

- [ ] **Step 1: Failing tests** (PostgreSQL):
  - `Erasing_removes_personal_data_and_keeps_the_rows`: both rows exist, name and description are gone, no services, no subscriptions.
  - `Written_reviews_stay_without_a_name`: another player's page shows the review with `AuthorName == "Smazaný účet"` and the same average.
  - `Received_reviews_are_deleted`.
  - `Shared_picture_is_not_returned`: two players with the same picture ID; erasing one returns only its other picture.
  - `Display_name_is_free_again` and `Erasing_twice_changes_nothing`.
  - Application: a storage that throws still lets the deletion succeed.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement. Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** "Erase profiles, services and pictures of a deleted account".

### Task 3: Finish what was interrupted
**Files:**
- Create: `src/Zagejmi.Application/Auth/Users/DeleteUser/EraseAbandonedAccountsHandler.cs`, `src/Zagejmi.Infrastructure/Auth/Users/AccountErasureService.cs`
- Modify: `ZagejmiInfrastructureExtensions.cs`, `IOrderMessageRepository` + `OrderMessageRepository`
- Test: `AccountDeletionTests.cs`, `OrderRepositoryTests.cs`

**Interfaces, consumes:** `AccountEraser`, `IProfileEraser.GetAbandonedUserIdsAsync`. **Produces:** `EraseAbandonedAccountsHandler.Handle(CancellationToken)`, run hourly.

The job erases abandoned profiles created more than an hour ago, 50 per round, and deletes messages of erased profiles once their order is closed.
One failing account is logged and does not stop the others.

- [ ] **Step 1: Failing tests:** `Job_finishes_an_interrupted_deletion`; `Job_leaves_a_registration_in_progress_alone` (profile 59 minutes old);
  `One_failing_account_does_not_stop_the_others`; `Messages_go_away_once_the_order_is_closed`.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement** like `OrderTimeoutService`. **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** "Finish interrupted account deletions in the background".

### Task 4: Sign out everywhere
**Files:**
- Modify: `src/Zagejmi.Api/Services/AccessTokenValidator.cs`, `ZagejmiAuthenticationExtensions.cs`, `IUserRepository` + `UserRepository` (`Task<bool> ExistsAsync(Guid id, CancellationToken)`)
- Test: `tests/Zagejmi.Api.Tests/{ApiAuthenticationTests,JwtAuthenticationStateProviderTests}.cs`, `TestJwt.cs`, `UserRepositoryTests.cs`

- [ ] **Step 1: Failing tests:** `Token_of_a_deleted_user_is_refused` (API answers 401) and `Open_page_signs_out_when_the_user_is_deleted` (`RevalidateAsync` returns false).
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement** in both places that check revocation. **Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** "Refuse tokens of deleted users".

### Task 5: Hash the mailbox of the sign-up bonus
**Files:**
- Create: `src/Zagejmi.Application/Auth/Users/Abstractions/IEmailFingerprint.cs`, `src/Zagejmi.Infrastructure/Auth/Users/EmailFingerprint.cs`
- Modify: `UserRepository.TryClaimSignUpBonusAsync`, `AccountErasureService.cs`, `ZagejmiInfrastructureExtensions.cs`
- Test: `tests/Zagejmi.Infrastructure.Tests/Auth/UserRepositoryTests.cs`

**Interfaces, produces:** `string IEmailFingerprint.Of(string canonicalEmail)`: `"h1:"` + lowercase hex HMAC-SHA256. The key is derived from the existing
password pepper with HKDF and the label `email-fingerprint`, so no new secret is needed on the server.

The column keeps its name. A claim first looks for the plain address and converts it, then inserts the hash. The hourly job converts the remaining plain
rows in batches, so no separate step is needed when deploying. Changing the pepper makes old bonuses claimable again; say so in `deploy/README.md`.

- [ ] **Step 1: Failing tests:** `Claim_stores_no_readable_address`; `Claim_stored_as_plain_text_still_blocks_a_second_bonus`;
  `Two_claims_at_once_give_one_bonus`; `Remaining_plain_claims_are_converted` (run twice, the second run changes nothing).
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement. Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Commit** "Store only a fingerprint of mailboxes that got the bonus".

### Task 6: Page, email and docs
**Files:**
- Create: `src/Zagejmi.Api/Components/Elements/DeleteAccountPanel.razor`
- Modify: `ProfileSettings.razor`, `SidebarMenu.cs` (`/profile/settings#delete-account`, "Smazat účet"), `DeleteUserHandler.cs`, `README.md`,
  `deploy/README.md`, `docs/product/PRODUCT_BLUEPRINT.md`
- Test: `SidebarMenuTests.cs`, `AccountDeletionTests.cs`

**Interfaces, consumes:** `GetAccountDeletionHandler`, `DeleteUserHandler`, `JwtAuthenticationStateProvider.SignOutAsync()`.

The panel shows the lines from the spec that apply, the password and, only when `LosesGoins`, the checkbox. An open payout shows a link to
`/wallet` instead of the form. After a refusal the summary loads again and the password stays filled in. After success it signs out and goes to `/`. The email, subject
"Účet je smazaný", goes to the address read before the deletion; a failed email is logged and changes nothing.

- [ ] **Step 1: Failing tests:** the settings sidebar contains the link; `Deleted_user_gets_an_email`; `Failing_email_does_not_undo_the_deletion`.
- [ ] **Step 2: Run.** Expected: FAIL. **Step 3: Implement. Step 4: Run.** Expected: PASS.
- [ ] **Step 5: Check in the running app** on a copy of the database, desktop and phone width: wrong password; a customer with paid Goins; a player with an
  open payout; a player with services, pictures and written reviews, then the picture URL gives 404 and the review says "Smazaný účet"; a second browser is signed out;
  registration with the same mailbox gets no bonus.
- [ ] **Step 6: Run all four test projects.** Expected: all pass, no build warnings. Update the docs. **Commit** "Let users delete their account in the settings".
