---
tags: [adr, messaging]
status: accepted
date: 2026-12-17
---
# ADR-0006: RabbitMQ.Client for messaging, with our own outbox and consumers

Answers the "client library" open question in [[ADR-0004 PostgreSQL and RabbitMQ]].

## Context
Services exchange commands and events through RabbitMQ ([[Messaging]]). Every publisher needs a transactional outbox, and every consumer needs acknowledgements, retries, dead-lettering and protection against duplicate delivery. A messaging framework would provide these; the plain client would not.

This project exists to learn and show these patterns (README: "Key Engineering Concepts": outbox, idempotency, retries, dead-letter queues). The system has few message types and one saga.

## Decision
- Use the official **`RabbitMQ.Client`** (7.x, async API) directly. No messaging framework.
- Build the small pieces ourselves, once, and reuse them in each service:
  - topology declaration at startup (exchanges, the service's queue, bindings, dead-letter queue);
  - a transactional **outbox** table plus a background publisher using **publisher confirms**;
  - a consumer loop with **manual acks**, a limited number of unacknowledged messages, retry with delay, and dead-lettering;
  - an inbox (processed-messages) table where an operation is not naturally idempotent.
- Message contracts and conventions live in `Contracts/` (see [[Messaging]]). The shared pieces are in the `Messaging` library ([[ADR-0008 Messaging library]]).
- Tests that need a broker use **`Testcontainers.RabbitMq`** (test projects only), in the same way as [[ADR-0003 Integration tests with Testcontainers]].

## Alternatives considered
| Option | Why not |
|---|---|
| MassTransit | Provides outbox, retries and sagas, which hides the patterns this project is meant to practise. Its licence also changed: v9 became commercial and v8 support was announced to end around the end of 2026. Check the current terms before choosing it later. |
| Wolverine / NServiceBus | Same trade-off as MassTransit (NServiceBus also has a commercial licence). |
| Plain HTTP between services | Rejected in [[ADR-0004 PostgreSQL and RabbitMQ]]. |

## Consequences
- More code to write and maintain: outbox, consumer loop and topology setup. It is kept small and shared conventions are tested in `tests/Contracts.Tests`.
- We control and understand every reliability mechanism; nothing is hidden.
- Moving to a framework later is possible: the contracts are plain records with no library types in them.
- New dependencies: `RabbitMQ.Client` (services, from the outbox and consumer steps on; tests already) and `Testcontainers.RabbitMq` (tests only).
- Docker must be running for the broker tests, as for the database tests.
