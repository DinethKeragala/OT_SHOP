---
tags: [service]
status: in-progress
code: OrderManagementPlatform/InventoryService
---
# InventoryService

**Responsibility:** Stock quantities and inventory reservations. The single source of truth for how many units of a product exist and how many are held for orders.

## Owns
Database `inventory_db` (PostgreSQL, own container; see [[ADR-0001 Database per service]] and [[ADR-0004 PostgreSQL and RabbitMQ]]). Stock is keyed by the product id from [[ProductService]]; product names and prices are not copied here.

**`stock_items`**: one row per product.

| Field | Notes |
|---|---|
| `product_id` | Guid, primary key; the id ProductService assigned |
| `on_hand` | Units physically in stock, including reserved ones; `>= 0` |
| `reserved` | Units held for pending reservations; `0 <= reserved <= on_hand` (CHECK constraint) |
| `created_at`, `updated_at` | UTC |
| `xmin` | PostgreSQL row version, used for optimistic concurrency |

`available = on_hand - reserved` is computed, not stored.

**`reservations`** + **`reservation_lines`**: stock held for one order.

| Field | Notes |
|---|---|
| `id` | Guid |
| `order_id` | Unique: one reservation per order (makes reserving idempotent) |
| `status` | `Pending`, `Committed`, `Released` or `Rejected` |
| `expires_at` | Set while `Pending` (default hold 15 min, `Reservations:HoldMinutes`); not enforced yet |
| lines | `(reservation_id, product_id)` key, `quantity > 0` |

```mermaid
stateDiagram-v2
    [*] --> Pending: reserve, enough stock\n(reserved += qty)
    [*] --> Rejected: reserve, any line short\n(nothing held)
    Pending --> Committed: commit\n(on_hand -= qty, reserved -= qty)
    Pending --> Released: release\n(reserved -= qty)
```

Design and concurrency: [[ADR-0005 Stock reservation model]].

## API
Base route `/api/inventory`. Details and error codes: [[API Index]].

| Method | Route | Result |
|---|---|---|
| POST | `/api/inventory/items` | 201 + `Location` / 409 exists |
| GET | `/api/inventory/items/{productId}` | 200 / 404 |
| GET | `/api/inventory/items?productIds=&productIds=` | 200, batch (max 100) |
| POST | `/api/inventory/items/{productId}/adjustments` | 200 / 400 / 404 |
| POST | `/api/inventory/reservations` | 201 new, 200 repeat / 409 insufficient stock |
| GET | `/api/inventory/reservations/{orderId}` | 200 / 404 |
| POST | `/api/inventory/reservations/{orderId}/commit` | 204 / 404 / 409 |
| POST | `/api/inventory/reservations/{orderId}/release` | 204 / 404 / 409 |
| GET | `/health` | Health check (includes the database) |

## Publishes events
None yet. Planned (README, [[Order Saga]]); needs RabbitMQ, roadmap Phase 3:
- `InventoryReserved`: every line of an order was reserved.
- `InventoryReservationFailed`: at least one line had too little stock; nothing was reserved.

## Consumes events
None yet. Planned (README, [[Order Saga]]), each calling the existing use case:
- `OrderCreated` → reserve.
- Release request from [[OrderService]] after `PaymentFailed` → release. The message is not named in the README yet; see [[Order Saga]].
- Order confirmation → commit (trigger still open in [[Order Saga]]).

## Code structure
One project with folders ([[ADR-0002 Single-project layered service structure]]):
- `Domain/`: `StockItem`, `Reservation` (+ `ReservationLine`), their rules and status changes
- `Application/`: `StockService`, `ReservationService` (use cases), DTOs, `ConcurrencyRetry`
- `Infrastructure/`: `InventoryDbContext`, EF Core mapping, migrations, ProblemDetails exception handler
- `Controllers/`: `StockItemsController`, `ReservationsController` (thin)

Tests: `OrderManagementPlatform/tests/InventoryService.UnitTests` (domain rules) and `InventoryService.IntegrationTests` (HTTP API, idempotency and concurrent reservations against real PostgreSQL via Testcontainers, see [[ADR-0003 Integration tests with Testcontainers]]).

## Running locally
Docker Desktop must be running (see [[ProductService]] for the Docker setup notes).

1. Start the database from the repo root: `docker compose up -d inventory-db` (PostgreSQL 17 on `localhost:5434`, dev credentials in `docker-compose.yml`).
2. Run the service: `dotnet run --project OrderManagementPlatform/InventoryService --launch-profile http` (http://localhost:5174). Migrations are applied on startup in Development only.
3. Try requests in Swagger UI at http://localhost:5174/swagger (Development only) or with `InventoryService/InventoryService.http`.
4. Tests (Docker must be running): `dotnet test OrderManagementPlatform/OrderManagementPlatform.slnx`.

New migration: `dotnet ef migrations add <Name> --project InventoryService --output-dir Infrastructure/Migrations` (from `OrderManagementPlatform/`).

## Notes
- **No call to ProductService.** Stock rows are created explicitly with a product id that is trusted, so Inventory keeps working when ProductService is down. Planned: create them from a `ProductCreated` event.
- **All or nothing.** A reservation holds every line or none. Unknown products count as zero available.
- **Idempotent.** Repeating a reservation for the same order returns the stored result (including a stored rejection, even after a restock). Same order id with different lines → 409. Commit and release twice → no-op; release of a rejected reservation → no-op.
- **Concurrency.** Racing requests on the same stock row are detected by `xmin` and retried (up to 5 attempts); the CHECK constraint is the last guard against overselling.
- **Planned:** expiry job releasing `Pending` reservations past `expires_at` (partial index already in place); RabbitMQ consumers and outbox; stock movement history; route through [[ApiGateway]]; auth.

Back to [[Overview]]
