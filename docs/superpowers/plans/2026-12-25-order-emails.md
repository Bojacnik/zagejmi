# Order Emails Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Each side of an order gets an email about every change it is waiting for.
**Architecture:** An outbox table `wallets.OrderNotices` is written in the order's own transaction; a background service
renders and sends due notices.
**Tech Stack:** ASP.NET Core, EF Core (PostgreSQL), MailKit, xUnit v3.
**Spec:** docs/superpowers/specs/2026-12-25-order-emails-and-messages-design.md

## Global Constraints
- No build warnings (StyleCop); Czech copy; existing migrations are never edited; no email addresses in logs.

## Review Focus
- SMTP down: the order is saved, the notice is retried later, one failure does not block the others for good.
- Player accepts before the notice is sent: no "accept it" email.
- Names and service names with HTML in them: encoded.
- Recipient deleted the account, or no admin is configured: skipped, not retried.
- A refused transition (someone else acted first) stores no notice.

### Task 1: Which notices a change creates
**Files:** `Application/Orders/Notices/OrderNotice.cs`, `OrderNotices.cs`; test `OrderNoticesTests`.
**Produces:** `OrderNotices.For(Order) : IReadOnlyList<OrderNotice>`, `OrderNotices.IsCurrent(OrderNoticeKind, Order)`.
- [x] Failing tests, implementation, green

### Task 2: Outbox storage
**Files:** `OrderNoticeRecord`, `WalletsContext`, `OrderRepository`, `OrderNoticeRepository`, migration `AddOrderNotices`.
**Produces:** `IOrderNoticeRepository.GetDueAsync/CompleteAsync/RetryAsync`.
- [x] Failing PostgreSQL tests, implementation, green

### Task 3: Text and delivery
**Files:** `OrderNoticeEmail.cs`, `DeliverOrderNoticesHandler.cs`, `ISiteLinks`, `OrderNoticeService`,
`IProfileRepository.GetOwnerUserIdAsync`; tests `DeliverOrderNoticesTests`.
- [x] Failing tests, implementation, green

### Task 4: Check with a local mail catcher, update Blueprint and README
- [x] Full order life cycle in the running app; docs; all suites; draft PR
