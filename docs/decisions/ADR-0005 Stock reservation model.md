---
tags: [adr, inventory, concurrency]
status: accepted
date: 2026-12-15
---
# ADR-0005: Stock reservation model

## Context
[[InventoryService]] must hold stock for an order until the [[Order Saga]] confirms or cancels it, and must never sell the same unit twice when many orders arrive at once. Its reservation operations will later be triggered by RabbitMQ messages, which are delivered at least once ([[ADR-0004 PostgreSQL and RabbitMQ]]), so every operation must be safe to repeat. Stock needs a product id, but calling [[ProductService]] on every write would make Inventory unavailable whenever ProductService is down.

## Decision
- **Stock per product.** `stock_items` keeps `on_hand` and `reserved`; `available = on_hand - reserved`. Reserving raises `reserved`; committing lowers both (the units leave); releasing lowers `reserved`.
- **One reservation per order**, with a unique index on `order_id`. A reservation is **all or nothing**: if any line is short it is stored as `Rejected` and nothing is held.
- **Idempotency by order id.** A repeated reserve returns the stored reservation, including a stored rejection, so a redelivered `inventory.reserve` command always gets the same answer. Same order id with different lines is a 409. Commit and release of an already committed or released reservation do nothing.
- **Optimistic concurrency with retry.** Each `stock_items` row uses PostgreSQL `xmin` as its version (same as ProductService). An operation reads, applies the domain rules on the entity and saves; if it lost a race (`xmin` mismatch, unique violation on a concurrent insert, deadlock or serialization failure) it clears the change tracker and runs again, up to 5 attempts with a small random back-off. After that the request fails with 409.
- **Database guard.** CHECK constraints (`on_hand >= 0`, `0 <= reserved <= on_hand`, `quantity > 0`) reject any write that would oversell, even if application code is wrong.
- **Stock rows are created explicitly** (`POST /api/inventory/items`) with a product id that is trusted, without a call to ProductService. Later a `ProductCreated` event can create them.
- **Reservations expire** (`expires_at`, default 15 minutes, `Reservations:HoldMinutes`), but nothing enforces it until the expiry job is built.

## Alternatives considered
| Option | Why not |
|---|---|
| Pessimistic row locks (`SELECT … FOR UPDATE`) | Raw SQL around EF Core, and the rules would leave the entity. Contention per product is low for this system, so retries are rare. |
| Conditional SQL update (`… WHERE on_hand - reserved >= qty`) | No retry needed, but the business rule moves into SQL and multi-line all-or-nothing needs extra handling. |
| Validate the product id with ProductService over HTTP | Couples the two services in time; Inventory would fail when ProductService is down. |
| Do not store rejections | A redelivered `inventory.reserve` after a restock could succeed after `inventory.reservation-failed` was already published, so the saga would see two different answers. |

## Consequences
- Overselling is prevented twice: by the version check in the application and by the CHECK constraints in the database. Integration tests race 10 orders for 3 units.
- Under very heavy contention on one product, some requests may use up their retries and get a 409; callers (later, message consumers) retry.
- The planned message consumers can call `ReservationService` directly; no extra deduplication table is needed for these operations.
- An unknown product id counts as zero stock, so an order for a product without a stock row is rejected, not failed.
- Stock changes are not recorded as history yet; add a movements table if auditing is needed.
