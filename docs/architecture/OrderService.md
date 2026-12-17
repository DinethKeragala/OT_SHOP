---
tags: [service]
status: built
code: OrderManagementPlatform/OrderService
---
# OrderService

**Responsibility:** Order creation and lifecycle; orchestrates the [[Order Saga]] ([[ADR-0007 Order saga orchestration]]).

## Owns
Database `order_db` (PostgreSQL, on the shared local server; see [[ADR-0001 Database per service]] and [[ADR-0012 One local PostgreSQL server]]).

**`orders`** + **`order_lines`**

| Field | Notes |
|---|---|
| `id` | Guid (version 7, time-ordered) |
| `customer_id`, `customer_email` | Who placed the order: `sub` and `email` from their access token, copied at placement. Orders from before this column have an empty id and email: only admins see them |
| `status` | `AwaitingStock`, `AwaitingPayment`, `Confirmed`, `Cancelled` |
| `total`, `currency` | Sum of the lines; one currency per order |
| `deadline` | When the current waiting step times out; null once final ([[ADR-0010 Saga timeouts and reservation expiry]]) |
| `cancellation_reason`, `payment_id` | Set when the order ends |
| `created_at`, `updated_at`, `xmin` | UTC; `xmin` for optimistic concurrency (a timeout and a reply racing on one order cannot both win) |
| lines | `product_id`, `sku`, `product_name`, `unit_price`, `quantity`: **copied from [[ProductService]] when the order is placed** ([[ADR-0009 Order prices from ProductService]]) |

**`outbox_messages`**: saga commands and order events waiting to be published ([[ADR-0008 Messaging library]]).

```mermaid
stateDiagram-v2
    [*] --> AwaitingStock: POST /api/orders\nsend inventory.reserve
    AwaitingStock --> AwaitingPayment: inventory.reserved\nsend payment.process
    AwaitingStock --> Cancelled: inventory.reservation-failed\nor stock timeout (+ inventory.release)
    AwaitingPayment --> Confirmed: payment.completed\nsend inventory.commit, publish order.confirmed
    AwaitingPayment --> Cancelled: payment.failed or payment timeout\nsend inventory.release
    AwaitingPayment --> Cancelled: inventory.reservation-expired
    Cancelled --> [*]: publish order.cancelled
    Confirmed --> [*]
```

## API
Base route `/api/orders`. Details: [[API Index]].

**Access:** every endpoint needs a signed-in user. Customers place orders for themselves and see only their own (someone else's order is a 404); `Admin` sees all orders. Access tokens: [[ADR-0013 Authentication with IdentityService and JWT]]. `401` = no valid token, `403` = token without the needed role.

| Method | Route | Result |
|---|---|---|
| POST | `/api/orders` | 202 + `Location`, status `AwaitingStock` / 400 / 503 ProductService down |
| GET | `/api/orders/{id}` | 200 / 404 |
| GET | `/api/orders?page=&pageSize=&status=` | 200, paged, newest first |
| GET | `/health` | Database + RabbitMQ (`Degraded` without the broker) |

## Sends commands
`inventory.reserve`, `payment.process`, `inventory.commit`, `inventory.release` (see [[Messaging]]).

## Publishes events
`order.confirmed`, `order.cancelled`, with the customer (`customerId`, `customerEmail`) and the amount (`total`, `currency`) so subscribers such as NotificationService need not call back.

## Consumes events
`inventory.reserved`, `inventory.reservation-failed`, `inventory.reservation-expired`, `payment.completed`, `payment.failed`. Duplicates and late replies are ignored (the order's state decides); replies for unknown orders are ignored.

## Calls
[[ProductService]] `GET /api/products/{id}` once per product when an order is placed (5 s timeout). Down → 503, nothing stored.

## Code structure
One project with folders ([[ADR-0002 Single-project layered service structure]]):
- `Domain/`: `Order` (placement rules and saga steps), `OrderLine`
- `Application/`: `OrderPlacementService` (place, read), `OrderSaga` (reactions to replies and timeouts), `IProductCatalog`, DTOs, `SagaOptions`
- `Infrastructure/`: `OrderDbContext`, EF mapping, migrations, `ProductCatalogClient` (HTTP), `OrderTimeoutJob`, ProblemDetails handler
- `Consumers/`: one thin handler per reply event
- `Controllers/`: `OrdersController`

Tests: `OrderService.UnitTests` (order rules and saga steps) and `OrderService.IntegrationTests` (API and full saga over a real broker and database; the tests play InventoryService and PaymentService and fake ProductService).

## Running locally
Start [[IdentityService]] first: the API checks access tokens against its public key, and the `.http` file logs in before its other requests ([[ADR-0013 Authentication with IdentityService and JWT]]).

1. `docker compose up -d postgres rabbitmq` (PostgreSQL 17 on `localhost:5433`, database `order_db`; see [[ADR-0012 One local PostgreSQL server]]).
2. Run [[IdentityService]] (5101), [[ProductService]] (5281), [[InventoryService]] (5174) and [[PaymentService]] (5093), then `dotnet run --project OrderManagementPlatform/OrderService --launch-profile http` (http://localhost:5074, Swagger at `/swagger`).
3. Try `OrderService/OrderService.http`. Settings: `Services:ProductService` (base URL), `Saga:StockTimeout` (5 min), `Saga:PaymentTimeout` (10 min), `RabbitMq:*`.

## Notes
- **Payments are mocked** ([[ADR-0011 Mock payment service]]): totals up to 1000 are approved, larger totals are declined. Place a bigger order to see the cancel path. If PaymentService is not running, `payment.process` stays in the outbox (no queue is bound, so the broker returns it), is retried every minute, and the order is cancelled by the payment timeout.
- **Payment after cancellation** (for example after a timeout) is logged as an error: it would need a refund, which the mock does not do.
- **Planned:** idempotent order placement (`Idempotency-Key` header); it would also make cart checkout safe to retry ([[ADR-0014 Cart checkout through OrderService over HTTP]]).

Back to [[Overview]]
