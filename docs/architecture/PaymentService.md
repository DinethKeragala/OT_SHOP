---
tags: [service]
status: built
code: OrderManagementPlatform/PaymentService
---
# PaymentService

**Responsibility:** Charges orders for the [[Order Saga]] and records the result. **This is a mock:** no real payment provider is called. A fake gateway approves or declines each charge using a fixed rule ([[ADR-0011 Mock payment service]]).

## Owns
Database `payment_db` (PostgreSQL, on the shared local server; see [[ADR-0001 Database per service]] and [[ADR-0012 One local PostgreSQL server]]).

**`payments`**: one row per order.

| Field | Notes |
|---|---|
| `id` | Guid (v7); sent to OrderService as `paymentId` |
| `order_id` | Unique: one payment per order (makes charging idempotent) |
| `amount`, `currency` | Copied from `payment.process` |
| `status` | `Completed` or `Failed` |
| `failure_reason` | Set when `Failed` |
| `created_at` | UTC |

Also `outbox_messages`, the transactional outbox for the replies ([[ADR-0008 Messaging library]]).

## Mock gateway
`IPaymentGateway` is the seam where a real provider would plug in. The only implementation today is `MockPaymentGateway`:
- It waits `MockPaymentGateway:ProcessingDelay` (default **2 s**) to act like a network call.
- It **declines** any amount above `MockPaymentGateway:DeclineAmountsAbove` (default **1000**) with "Card declined (mock: …)". Every other charge is approved.

So locally, an order total of 1000 or less is `Confirmed`, and a total above 1000 is `Cancelled` with its stock released.

## API
| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/payments/by-order/{orderId}` | 200 payment | 404 |
| GET | `/health` | 200 `Healthy` (or `Degraded` without RabbitMQ) | 503 |

Payments are only created through messages. There is no endpoint to charge. `/api/payments/…` needs the `Admin` role ([[ADR-0013 Authentication with IdentityService and JWT]]). Shapes: [[API Index]].

## Consumes
Queue `payment-service`: command `payment.process` (`orderId`, `amount`, `currency`). See [[Messaging]].

## Publishes
- `payment.completed` (`orderId`, `paymentId`) when the charge is approved.
- `payment.failed` (`orderId`, `reason`) when it is declined, or when the command is invalid (amount ≤ 0, or a currency that is not 3 letters).

The reply is written to the outbox in the same transaction as the payment row.

## Idempotency
- If a payment already exists for the order, the stored result is sent again; nothing is charged twice.
- If two copies of the command run at the same time, the unique `order_id` index rejects the second save. The consumer retries it, and the retry finds the existing payment and re-sends its reply.

## Code structure
One project with folders ([[ADR-0002 Single-project layered service structure]]):
- `Domain/`: `Payment`, `PaymentStatus`
- `Application/`: `PaymentProcessor` (charge, record, reply), `IPaymentGateway`
- `Infrastructure/`: `PaymentDbContext`, migrations, `MockPaymentGateway`
- `Consumers/`: `ProcessPaymentHandler`
- `Controllers/`: `PaymentsController`

Tests: `PaymentService.UnitTests` (mock gateway rule) and `PaymentService.IntegrationTests` (over a real broker and database: approved, declined, invalid, duplicate command, 404, health).

## Running locally
Start [[IdentityService]] first: the API checks access tokens against its public key, and the `.http` file logs in before its other requests ([[ADR-0013 Authentication with IdentityService and JWT]]).

1. `docker compose up -d postgres rabbitmq` (PostgreSQL 17 on `localhost:5433`, database `payment_db`; see [[ADR-0012 One local PostgreSQL server]]).
2. `dotnet run --project OrderManagementPlatform/PaymentService --launch-profile http` (http://localhost:5093, Swagger at `/swagger`).
3. Place an order through [[OrderService]] and read its payment with `PaymentService/PaymentService.http`.

## Not covered (mock limits)
- No refunds. A payment that completes after its order was cancelled is still only logged as an error in OrderService.
- No customer, card or payment-method data, and no authorise/capture split. The charge is final.

Back to [[Overview]]
