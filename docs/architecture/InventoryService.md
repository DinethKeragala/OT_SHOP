---
tags: [service]
status: built
code: OrderManagementPlatform/InventoryService
---
# InventoryService

**Responsibility:** Stock quantities and inventory reservations. The single source of truth for how many units of a product exist and how many are held for orders.

## Owns
Database `inventory_db` (PostgreSQL, on the shared local server; see [[ADR-0001 Database per service]] and [[ADR-0012 One local PostgreSQL server]]; [[ADR-0004 PostgreSQL and RabbitMQ]]). Stock is keyed by the product id from [[ProductService]]; product names and prices are not copied here.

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
| `status` | `Pending`, `Committed`, `Released`, `Rejected` or `Expired` |
| `expires_at` | Set while `Pending` (default hold 15 min, `Reservations:HoldMinutes`); the expiry job releases it after that |
| lines | `(reservation_id, product_id)` key, `quantity > 0` |

```mermaid
stateDiagram-v2
    [*] --> Pending: reserve, enough stock\n(reserved += qty)
    [*] --> Rejected: reserve, any line short\n(nothing held)
    Pending --> Committed: commit\n(on_hand -= qty, reserved -= qty)
    Pending --> Released: release\n(reserved -= qty)
    Pending --> Expired: expiry job, past expires_at\n(reserved -= qty)
```

**`outbox_messages`**: replies to the saga waiting to be published ([[ADR-0008 Messaging library]]).

Design and concurrency: [[ADR-0005 Stock reservation model]]. Expiry: [[ADR-0010 Saga timeouts and reservation expiry]].

## API
Base route `/api/inventory`. Details and error codes: [[API Index]].

**Access:** every endpoint except `/health` needs the `Admin` role. The saga does not use this API; it sends RabbitMQ commands. Access tokens: [[ADR-0013 Authentication with IdentityService and JWT]]. `401` = no valid token, `403` = token without the needed role.

| Method | Route | Result |
|---|---|---|
| POST | `/api/inventory/items` | 201 + `Location` / 409 exists |
| GET | `/api/inventory/items/{productId}` | 200 / 404 |
| GET | `/api/inventory/items?productIds=&productIds=` | 200, batch (max 100) |
| POST | `/api/inventory/items/{productId}/adjustments` | 200 / 400 / 404 |
| POST | `/api/inventory/reservations` | 201 new, 200 repeat / 409 insufficient stock (also sends the saga reply) |
| GET | `/api/inventory/reservations/{orderId}` | 200 / 404 |
| POST | `/api/inventory/reservations/{orderId}/commit` | 204 / 404 / 409 |
| POST | `/api/inventory/reservations/{orderId}/release` | 204 / 404 / 409 |
| GET | `/health` | Database + RabbitMQ (`Degraded` without the broker) |

## Publishes events
Replies to [[OrderService]] (contracts in `Contracts/Inventory`, see [[Messaging]]), written to the outbox in the same transaction as the change:
- `inventory.reserved`: every line of an order was reserved (also sent again for a repeated reserve).
- `inventory.reservation-failed`: at least one line had too little stock; nothing was reserved.
- `inventory.reservation-expired`: the expiry job released a pending reservation.

## Consumes commands
From [[OrderService]] as saga orchestrator ([[ADR-0007 Order saga orchestration]]), queue `inventory-service`, each calling the same use case as the HTTP API:
- `inventory.reserve` → reserve, then reply with one of the events above.
- `inventory.commit` → commit (after payment completed). No reservation, or not pending → dead-letter queue.
- `inventory.release` → release (compensation). No reservation → ignored (logged); committed → dead-letter queue.

Invalid commands (for example quantity 0) go to the dead-letter queue `inventory-service.dlq` at once; other failures are retried (`RabbitMq:MaxDeliveryAttempts`, `RabbitMq:RetryDelay`).

## Code structure
One project with folders ([[ADR-0002 Single-project layered service structure]]):
- `Domain/`: `StockItem`, `Reservation` (+ `ReservationLine`), their rules and status changes
- `Application/`: `StockService`, `ReservationService` (use cases), DTOs, `ConcurrencyRetry`
- `Infrastructure/`: `InventoryDbContext`, EF Core mapping, migrations, `ReservationExpiryJob`, ProblemDetails exception handler
- `Consumers/`: one thin handler per command
- `Controllers/`: `StockItemsController`, `ReservationsController` (thin)

Tests: `OrderManagementPlatform/tests/InventoryService.UnitTests` (domain rules) and `InventoryService.IntegrationTests` (HTTP API, idempotency and concurrent reservations against real PostgreSQL via Testcontainers, see [[ADR-0003 Integration tests with Testcontainers]]; commands and replies over a real RabbitMQ container, with the test playing OrderService).

## Running locally
Start [[IdentityService]] first: the API checks access tokens against its public key, and the `.http` file logs in before its other requests ([[ADR-0013 Authentication with IdentityService and JWT]]).

Docker Desktop must be running (see [[ProductService]] for the Docker setup notes).

1. Start the database and broker from the repo root: `docker compose up -d postgres rabbitmq` (PostgreSQL 17 on `localhost:5433`, database `inventory_db`; see [[ADR-0012 One local PostgreSQL server]]). Without the broker the HTTP API still works; messages wait in the outbox.
2. Run the service: `dotnet run --project OrderManagementPlatform/InventoryService --launch-profile http` (http://localhost:5174). Migrations are applied on startup in Development only.
3. Try requests in Swagger UI at http://localhost:5174/swagger (Development only) or with `InventoryService/InventoryService.http`.
4. Tests (Docker must be running): `dotnet test OrderManagementPlatform/OrderManagementPlatform.slnx`.

New migration: `dotnet ef migrations add <Name> --project InventoryService --output-dir Infrastructure/Migrations` (from `OrderManagementPlatform/`).

## Notes
- **No call to ProductService.** Stock rows are created explicitly with a product id that is trusted, so Inventory keeps working when ProductService is down. Planned: create them from a `ProductCreated` event.
- **All or nothing.** A reservation holds every line or none. Unknown products count as zero available.
- **Idempotent.** Repeating a reservation for the same order returns the stored result (including a stored rejection, even after a restock) and sends the reply again. Same order id with different lines → 409. Commit and release twice → no-op; release of a rejected or expired reservation → no-op.
- **Concurrency.** Racing requests on the same stock row are detected by `xmin` and retried (up to 5 attempts); the CHECK constraint is the last guard against overselling.
- **Expiry** is a safety net: OrderService's own timeouts are shorter than the hold, so it normally commits or releases first ([[ADR-0010 Saga timeouts and reservation expiry]]). A commit that arrives after expiry is dead-lettered.
- **Planned:** stock movement history.

Back to [[Overview]]
