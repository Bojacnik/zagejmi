# Order Messages Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** The customer and the player agree on when and where to play directly at the order.
**Architecture:** Messages live in `wallets.OrderMessages`. A new one is stored under a lock of its order, together with
the email it asks for (the outbox from the order emails plan).
**Tech Stack:** Blazor Server, EF Core (PostgreSQL), xUnit v3.
**Spec:** docs/superpowers/specs/2026-12-25-order-emails-and-messages-design.md

## Global Constraints
- At most 1 000 characters; no writing in ghost mode or at a closed order; the text never goes into an email.

## Review Focus
- The order closes while a message is being written: refused, the thread stays readable.
- Several messages in a row: one email until the other side reads them.
- A user marks someone else's messages as read: ignored.
- Text with HTML, line breaks or control characters: shown as plain text, storable.
- The author deletes the account: their messages at closed orders are deleted.

### Task 1: Storage
**Files:** `OrderMessage`, `IOrderMessageRepository`, `OrderMessageRepository`, `WalletsContext`, migration `AddOrderMessages`.
- [x] PostgreSQL tests, implementation, green

### Task 2: Sending, reading and the email
**Files:** `SendOrderMessageHandler`, `ReadOrderMessagesHandler`, `PlaceOrderHandler`, `DeliverOrderNoticesHandler`, `DeleteUserHandler`.
- [x] Handler tests, implementation, green

### Task 3: Order dialog and order card
**Files:** `OrderDialog.razor`, `OrderMessages.razor`, `OrderCard.razor`, `Orders.razor`.
- [x] Checked in the running app on desktop and phone as the customer, the player and an admin; docs; draft PR
