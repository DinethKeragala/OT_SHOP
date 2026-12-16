---
tags: [adr, saga, reliability]
status: accepted
date: 2026-12-17
---
# ADR-0010: Saga timeouts and reservation expiry

Answers the "reservation expiry" and "payment timeout" open questions in [[Order Saga]].

## Context
A step of the saga may never be answered: PaymentService is down, a command was dead-lettered, or an order is abandoned. Without timeouts, orders wait forever and stock stays held.

## Decision
Two independent mechanisms, with the orchestrator acting first:

1. **OrderService timeouts** (primary). Each waiting order has a `deadline`:
   - `AwaitingStock`: `Saga:StockTimeout`, default **5 min** after placement.
   - `AwaitingPayment`: `Saga:PaymentTimeout`, default **10 min** after the stock was reserved.

   `OrderTimeoutJob` checks every 30 s. A due order is cancelled; OrderService sends `inventory.release` (harmless if nothing is held) and publishes `order.cancelled`.
2. **InventoryService reservation expiry** (safety net). A `Pending` reservation expires `Reservations:HoldMinutes` (default **15 min**) after it was made. `ReservationExpiryJob` checks every 30 s, releases the stock, marks the reservation `Expired` and publishes `inventory.reservation-expired`. OrderService cancels the order if it is still waiting.

**Rule:** the hold time must be longer than the payment timeout (15 > 10), so normally OrderService releases or commits before Inventory expires anything.

Races are settled by optimistic concurrency on the order (`xmin`): a timeout and a reply cannot both change the same order; the loser is retried or skipped and then sees the final state.

## Consequences
- Every order ends in `Confirmed` or `Cancelled` within about 15 minutes, even if other services fail.
- Stock is never held forever, even if OrderService is down.
- **Late payment:** `payment.completed` after a timeout finds a cancelled order; it is ignored and logged as an error because the customer needs a refund. The mock PaymentService ([[ADR-0011 Mock payment service]]) has no refunds.
- **Commit after expiry:** if `inventory.commit` arrives after the reservation expired (only possible if the timing rule above is broken), InventoryService dead-letters it for a person to resolve.
- A reserve command processed after its order already timed out holds stock until expiry; the order stays cancelled.
- If PaymentService is not running, orders end `Cancelled` ("Timed out waiting for payment") after 10 minutes.
