# Stripe Top-Up Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** A customer buys Goins on Stripe's payment page, in test mode only.
**Architecture:** `wallets.TopUps` holds each purchase. One handler (`SyncTopUpHandler`) reads the payment from Stripe and
stores what changed together with its ledger transactions; the webhook, the return page and a background job only call it.
A version column makes concurrent calls safe.
**Tech Stack:** Blazor Server, EF Core (PostgreSQL), HttpClient, xUnit v3.
**Spec:** docs/superpowers/specs/2026-12-25-stripe-top-up-design.md

## Global Constraints
- 1 Goin = 1 CZK; packages 100, 250, 500, 1000; only paid Goins; test keys in Development only; no key in the repository.

## Review Focus
- Webhook, return page and job at the same moment: credited once.
- The payment has another amount, currency or is live: nothing is credited.
- Refund after the Goins were spent: debt, orders blocked, settled by the next paid Goins.
- A dispute is won after the Goins were taken: they come back.
- Someone opens the return page of another customer's top-up: not found.

### Task 1: Ledger and storage
**Files:** `TopUp`, `LedgerTransaction`, `ITopUpRepository`, `TopUpRepository`, `WalletsContext`, migration `AddTopUps`.
- [x] Domain and PostgreSQL tests, implementation, green

### Task 2: Use cases
**Files:** `StartTopUpHandler`, `SyncTopUpHandler`, `ProcessTopUpsHandler`, `GetTopUpOffersHandler`, `PlaceOrderHandler`, `AdminContacts`.
- [x] Handler tests, implementation, green

### Task 3: Stripe
**Files:** `StripePaymentGateway`, `StripeSettings`, `TopUpService`, `PaymentsController`.
- [x] Tests with a fake HTTP handler and signed webhooks, implementation, green

### Task 4: Pages
**Files:** `TopUp.razor`, `WalletPage.razor`, `WalletMenu.razor`, `OrderDialog.razor`, `PlayerPage.razor`.
- [x] Checked in the running app against a local stand-in for Stripe, desktop and phone; docs; draft PR
