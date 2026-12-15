---
tags: [architecture]
---
# Architecture overview

Microservices backend. Each service owns one business capability and its own database. Services talk through HTTP APIs (via [[ApiGateway]]) and RabbitMQ events.

The full diagram and roadmap are in the repository `README.md`.

## Data ownership
| Owner | Owns |
|---|---|
| [[ProductService]] | Product catalogue and pricing |
| [[InventoryService]] | Stock quantities and reservations |
| [[OrderService]] | Orders and their lifecycle |

No service reads or writes another service's database. See [[ADR-0001 Database per service]].

## Current vs planned
The README describes the **target** system. The code today is a subset:

| | Target (README) | Code today |
|---|---|---|
| Services | Identity, Product, Cart, Order, Inventory, Payment, Notification | Product and Inventory (in progress), Order (scaffolded) |
| Gateway | YARP API Gateway | `ApiGateway` project (scaffolded, no routes yet) |
| Layout | `src/backend/Services/...`, `tests/backend/...` | `OrderManagementPlatform/<Service>/`, `OrderManagementPlatform/tests/` |
| Infrastructure | Docker Compose with all DBs, RabbitMQ, Redis | `docker-compose.yml` with `product-db` and `inventory-db` |

Identity, Cart, Payment and Notification have no service notes yet; add them from the [[Service]] template when work starts.

## Code location
Solution: `OrderManagementPlatform/OrderManagementPlatform.slnx`
- `ApiGateway/`, `ProductService/`, `InventoryService/`, `OrderService/`
- `Contracts/`: shared message and DTO contracts
- `tests/`: `<Service>.UnitTests` and `<Service>.IntegrationTests` projects
- Service internals: [[ADR-0002 Single-project layered service structure]]

Local infrastructure: `docker-compose.yml` at the repo root (one PostgreSQL container per service, added as services are built).

## Related
- [[Order Saga]]
