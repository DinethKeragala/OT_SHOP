---
tags: [index]
---
# OT_SHOP Docs

Knowledge base for the Order & Inventory Management Platform. Open this `docs/` folder as an Obsidian vault.

## Architecture
- [[Overview]]: system shape, services, data ownership
- [[Order Saga]]: order processing workflow and compensations
- [[Messaging]]: RabbitMQ topology, message format, contract rules and catalog

## Services
- [[ApiGateway]]
- [[IdentityService]]
- [[CartService]]
- [[NotificationService]]
- [[ProductService]]
- [[InventoryService]]
- [[OrderService]]
- [[PaymentService]] (mock)

## Decisions
- [[ADR-0001 Database per service]]
- [[ADR-0002 Single-project layered service structure]]
- [[ADR-0003 Integration tests with Testcontainers]]
- [[ADR-0004 PostgreSQL and RabbitMQ]]
- [[ADR-0005 Stock reservation model]]
- [[ADR-0006 RabbitMQ.Client for messaging]]
- [[ADR-0007 Order saga orchestration]]
- [[ADR-0008 Messaging library]]
- [[ADR-0009 Order prices from ProductService]]
- [[ADR-0010 Saga timeouts and reservation expiry]]
- [[ADR-0011 Mock payment service]]
- [[ADR-0012 One local PostgreSQL server]]
- [[ADR-0013 Authentication with IdentityService and JWT]]
- [[ADR-0014 Cart checkout through OrderService over HTTP]]
- [[ADR-0015 Email notifications over SMTP]]
- [[ADR-0016 Services in Docker Compose]]

## API
- [[API Index]]

## Code graph
A generated graph of the actual code (graphify) is in `graphify-out/` at the repo root, outside this vault. Open `graphify-out/graph.html` in a browser, or read `GRAPH_REPORT.md`. Rebuild with `graphify update .`.

## Templates
New notes: use the templates in `templates/` (Ctrl+P → "Templates: Insert template").
- [[ADR]] for architecture decisions
- [[Service]] for a new service note
