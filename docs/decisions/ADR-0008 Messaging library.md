---
tags: [adr, messaging, reliability]
status: accepted
date: 2026-12-17
---
# ADR-0008: Shared messaging library: outbox, consumer, retries and dead-lettering

Implements [[ADR-0006 RabbitMQ.Client for messaging]]. Overview of the result: [[Messaging]].

## Context
Every service that takes part in the [[Order Saga]] needs the same mechanics: declare its queues, publish through a transactional outbox, consume with manual acks, retry transient failures with a delay, and park messages that cannot succeed. Writing them once per service would duplicate subtle code.

## Decision
One shared class library, `OrderManagementPlatform/Messaging/` (references `Contracts`, `RabbitMQ.Client`, EF Core Relational). A service enables it with one call:
`AddRabbitMqMessaging<TDbContext>(configuration, "inventory").AddHandler<ReserveInventory, ReserveInventoryHandler>()…`

**Topology** (declared by each service at startup; declarations are idempotent):
- Exchanges `otshop.commands` and `otshop.events` (topic, durable).
- Per service: `<name>-service` (main, bound to the handled message names), `<name>-service.retry`, `<name>-service.dlq`. All durable classic queues.

**Outbox** (`outbox_messages` table in each service's own database, added with `modelBuilder.AddOutbox()`):
- `db.AddToOutbox(message, now)` adds a row; the next `SaveChanges` stores it with the business change.
- `OutboxPublisher<TDbContext>` (background service) polls every second, takes up to 50 due rows with `FOR UPDATE SKIP LOCKED` (several instances can share the table), publishes each with **publisher confirms**, then marks it sent.
- **Commands are published as mandatory**: if no queue is bound (the target service never started), the broker returns the message, the row stays unsent and is retried with exponential back-off (2 s … 60 s). Events are not mandatory: an event nobody subscribes to yet is simply dropped.
- Sent rows are deleted after 7 days.

**Consumer** (`RabbitMqConsumer`, background service):
- Manual acks, prefetch 16, one DI scope per message. Ack only after the handler returns (its `SaveChanges` committed).
- On failure, copy the message to the retry queue with a per-message TTL (`RabbitMq:RetryDelay`, default 5 s) and an `x-retry-count` header, then ack the original. The retry queue dead-letters expired messages back into the main queue.
- After `RabbitMq:MaxDeliveryAttempts` (default 5), or at once for a `PoisonMessageException` (invalid body, unknown type, business rule that retrying cannot fix), copy it to the DLQ with `x-last-error`, `x-original-exchange`, `x-original-routing-key`.
- Copy-then-ack: a crash in between delivers twice, never zero times.

**Idempotency** stays in the handlers (natural idempotency: reservation per order, order state machine). There is **no inbox table** yet, because no current handler needs one.

**Health:** a `rabbitmq` health check reports `Degraded` (not `Unhealthy`) when the broker is unreachable: the HTTP API still works and the outbox catches up later.

## Alternatives considered
| Option | Why not |
|---|---|
| Copy the code into each service | Same subtle code three times; fixes would drift. |
| Retry by `BasicNack(requeue: true)` | Immediate redelivery in a tight loop, no delay, no attempt count. |
| Quorum queues with `x-delivery-limit` | Built-in poison handling, but no retry delay, and less visible for learning. Worth revisiting for a multi-node broker. |
| Retry delay as a queue argument (`x-message-ttl`) | Changing the delay would need the queue to be deleted and declared again (argument mismatch). Per-message TTL avoids that. |
| Inbox table for every handler | Extra table and write on every message, with no current need. |

## Consequences
- A new service gets reliable messaging with a few lines and one migration.
- At-least-once delivery everywhere: handlers must stay idempotent; reviewers check this.
- The outbox SQL uses PostgreSQL syntax (`FOR UPDATE SKIP LOCKED`, `jsonb`), which is fine under [[ADR-0004 PostgreSQL and RabbitMQ]].
- Messages are processed one at a time per service instance; scale by running more instances.
- An unsent command (for example `payment.process` while PaymentService is not running) keeps being retried once a minute and logs a warning each time.
- Tests: `tests/Messaging.IntegrationTests` (retry, dead-letter, outbox, mandatory commands) against real PostgreSQL and RabbitMQ containers.
