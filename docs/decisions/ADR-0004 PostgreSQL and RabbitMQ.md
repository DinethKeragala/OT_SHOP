---
tags: [adr, database, messaging]
status: accepted
date: 2026-12-15
---
# ADR-0004: PostgreSQL for service databases, RabbitMQ for messaging

Recorded after the fact: both were chosen when the project began (they are in the stack list in `OrderManagementPlatform/CLAUDE.md`). PostgreSQL is already used by [[ProductService]]. RabbitMQ is planned for the [[Order Saga]].

## Context
[[ADR-0001 Database per service]] gives every service its own database. The system therefore needs:
- **A database engine** that every service can use. Orders, stock and prices need ACID transactions, constraints and exact decimal maths.
- **A message broker.** Services cannot share transactions, so an order that spans [[OrderService]], [[InventoryService]] and payment is coordinated by events. The saga needs at-least-once delivery, retries and dead-letter queues. Each message must reach exactly one consumer, and some events need to reach several services.

Both must run locally in Docker, run in CI, and have a managed version on AWS.

## Decision
**PostgreSQL** (image `postgres:17`) for every service database, accessed through **EF Core** with the **Npgsql** provider.
- Each service has its own database and credentials. Locally they all live on one PostgreSQL server in `docker-compose.yml` (`localhost:5433`), one database and login per service ([[ADR-0012 One local PostgreSQL server]]; originally one container per database).
- The schema is managed by EF Core migrations stored in the service (`Infrastructure/Migrations/`). In Development, migrations run at startup. Other environments apply them as a separate deploy step.
- Services may rely on PostgreSQL features: unique indexes, `xmin` for optimistic concurrency, `ILIKE` search and `numeric` precision. Tests therefore run against real PostgreSQL ([[ADR-0003 Integration tests with Testcontainers]]).

**RabbitMQ** for asynchronous messages between services.
- Topic exchanges carry events, and each consuming service has its own durable queue.
- Failed messages are retried and then sent to a dead-letter queue.
- Messages are published through a transactional outbox in the publishing service's database. Consumers must be idempotent.
- Message contracts live in `Contracts/`.
- Locally the broker is the `rabbitmq` container in `docker-compose.yml` (image `rabbitmq:4-management`, AMQP on 5672, management UI on 15672).

## Alternatives considered
| Option | Why not |
|---|---|
| SQL Server | Works well with .NET, but has licence cost and smaller managed options on AWS. It offers no advantage for this workload. |
| MongoDB / document store | The data is relational (order lines, reservations). We need transactions and constraints within a service. |
| Kafka | Its strengths are a replayable log and high throughput, which the saga does not need. It is harder to run, and retries and dead-lettering must be built by hand. |
| AWS SQS/SNS | Ties local development to AWS or an emulator. RabbitMQ runs the same locally and in the cloud. |
| Redis Streams / Pub/Sub | Redis is already in the stack for caching, but Pub/Sub does not keep messages and Streams has weaker routing and dead-letter support. |
| HTTP calls only | Couples services in time: one service down breaks the whole order. Compensation steps become fragile. |

## Consequences
- One database engine and one broker for the team to learn, run and back up.
- Locally, Docker must be running for the databases, the broker and the integration tests.
- AWS: Amazon RDS for PostgreSQL and Amazon MQ for RabbitMQ (to be set up in Terraform).
- Each new service adds a database container, a connection string and its own migrations.
- Delivery is at-least-once, so every consumer must handle duplicates. The outbox adds a table and a background publisher to each service that publishes events.
- New dependencies: `Npgsql.EntityFrameworkCore.PostgreSQL` and `Microsoft.EntityFrameworkCore.Design` (already in ProductService). A RabbitMQ client library will be added when messaging is built.

## Open questions
Both answered:
- Client library: `RabbitMQ.Client`, see [[ADR-0006 RabbitMQ.Client for messaging]].
- Saga style: orchestration, see [[ADR-0007 Order saga orchestration]].
