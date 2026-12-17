---
tags: [architecture, messaging]
---
# Messaging

How services exchange messages over RabbitMQ. Decisions: [[ADR-0004 PostgreSQL and RabbitMQ]] (broker), [[ADR-0006 RabbitMQ.Client for messaging]] (library), [[ADR-0007 Order saga orchestration]] (flow), [[ADR-0008 Messaging library]] (outbox, consumer, retries). The flow itself is in [[Order Saga]].

## Topology
```mermaid
flowchart LR
    O[OrderService] -- commands --> C{{otshop.commands}}
    C -- "inventory.*" --> QI[(inventory-service)]
    C -- "payment.*" --> QP[(payment-service)]
    QI --> I[InventoryService]
    QP --> P[PaymentService]
    I -- events --> E{{otshop.events}}
    P -- events --> E
    O -- "order.*" --> E
    E -- "inventory.reserved, …" --> QO[(order-service)]
    E -- "order.*" --> QN[(notification-service)]
    QO --> O
```

- Two **topic exchanges**, both durable:
  - `otshop.commands`: a command goes to the one service that owns the data.
  - `otshop.events`: an event goes to every service that subscribes.
- The **routing key is the message name** (for example `inventory.reserve`).
- Each consuming service declares at startup:

| Queue | Purpose |
|---|---|
| `<service>-service` | Main queue, bound to the message names the service handles |
| `<service>-service.retry` | Failed messages wait here (per-message TTL), then return to the main queue |
| `<service>-service.dlq` | Messages that failed every attempt or can never succeed; check them in the management UI |

- Built today: `inventory-service` (commands `inventory.reserve`, `.commit`, `.release`) and `order-service` (events `inventory.reserved`, `.reservation-failed`, `.reservation-expired`, `payment.completed`, `payment.failed`) and `payment-service` (command `payment.process`, [[PaymentService]]) and `notification-service` (events `order.confirmed`, `order.cancelled`, [[NotificationService]]).
- Local broker: `rabbitmq` container in `docker-compose.yml` (AMQP 5672, management UI http://localhost:15672).

## Message format
| Part | Content |
|---|---|
| Body | JSON of the contract record: camelCase names, UTF-8 (`MessageJson` in `Contracts/Messaging`) |
| `type` property | Message name, for example `inventory.reserve`; consumers pick the type from it |
| `message_id` | New Guid per message. Consumers use it to detect duplicates |
| `correlation_id` | The order id, so one order's messages can be traced through the saga |
| `content_type` | `application/json` |
| `timestamp` | When the message was created (Unix seconds) |
| `delivery_mode` | Persistent (2), so messages survive a broker restart |

Publishers wait for **publisher confirms**. Consumers **ack after their database transaction commits**.

## Contract rules
Contracts live in `OrderManagementPlatform/Contracts/`, one folder per owning service. They are checked by `tests/Contracts.Tests`.
- A message is a `sealed record` implementing `ICommand` or `IEvent`, with a static `Name`.
- The name is `<owning service>.<action>`, lowercase, words joined by `-`. Commands are named after the service that handles them, events after the one that publishes them.
- Every message has a `Guid OrderId` (part of `IMessage`; sent as the correlation id).
- **Evolve by adding only:** new optional fields are fine (readers ignore unknown fields). Never rename or remove a field, or rename a message; a breaking change is a new message name.
- No logic and no library types in contracts.

## Message catalog
| Name | Kind | From → To | Body |
|---|---|---|---|
| `inventory.reserve` | command | Order → Inventory | `orderId`, `lines[{productId, quantity}]` |
| `inventory.commit` | command | Order → Inventory | `orderId` |
| `inventory.release` | command | Order → Inventory | `orderId`, `reason` |
| `inventory.reserved` | event | Inventory → Order | `orderId`, `expiresAt` |
| `inventory.reservation-failed` | event | Inventory → Order | `orderId`, `shortfalls[{productId, requested, available}]` |
| `inventory.reservation-expired` | event | Inventory → Order | `orderId` |
| `payment.process` | command | Order → Payment | `orderId`, `amount`, `currency` |
| `payment.completed` | event | Payment → Order | `orderId`, `paymentId` |
| `payment.failed` | event | Payment → Order | `orderId`, `reason` |
| `order.confirmed` | event | Order → any (Notification) | `orderId`, `customerId`, `customerEmail`, `total`, `currency` (the last four were added later and are null in older messages) |
| `order.cancelled` | event | Order → any (Notification) | `orderId`, `reason`, `customerId`, `customerEmail`, `total`, `currency` (same) |

## How a service uses it
Shared library `OrderManagementPlatform/Messaging/` ([[ADR-0008 Messaging library]]):

```csharp
// Program.cs
builder.Services.AddRabbitMqMessaging<InventoryDbContext>(builder.Configuration, serviceName: "inventory")
    .AddHandler<ReserveInventory, ReserveInventoryHandler>();

// DbContext.OnModelCreating: modelBuilder.AddOutbox();   then add a migration

// Publishing, inside a use case: stored with the business change, sent by the outbox publisher
db.AddToOutbox(new InventoryReserved(orderId, expiresAt), now);
await db.SaveChangesAsync(ct);

// Handling: idempotent; throw PoisonMessageException when retrying cannot help
public sealed class ReserveInventoryHandler(ReservationService s) : IMessageHandler<ReserveInventory> { … }
```

Settings: `ConnectionStrings:RabbitMq` (`amqp://otshop:otshop@localhost:5672` in Development) and section `RabbitMq`:

| Setting | Default | Meaning |
|---|---|---|
| `PrefetchCount` | 16 | Unacknowledged messages per consumer |
| `MaxDeliveryAttempts` | 5 | Tries before the dead-letter queue |
| `RetryDelay` | 00:00:05 | Wait in the retry queue |
| `OutboxPollInterval` | 00:00:01 | How often unsent rows are checked |
| `OutboxBatchSize` | 50 | Rows per publish batch |
| `OutboxRetention` | 7 days | Sent rows are then deleted |

## Reliability in practice
- **Broker down:** the HTTP APIs still work; `/health` reports `Degraded`; messages wait in each outbox and go out when the broker is back.
- **Service down:** its queue keeps the messages; nothing is lost.
- **Duplicates:** expected (outbox and consumer are both at-least-once). Handlers are idempotent.
- **Dead letters:** look in `<service>-service.dlq` in the management UI; headers `x-last-error`, `x-retry-count`, `x-original-routing-key` say what happened. To retry, move the message back to `otshop.commands`/`otshop.events` with its original routing key (management UI "Move messages" needs the shovel plugin, or republish by hand).

Back to [[Overview]]
