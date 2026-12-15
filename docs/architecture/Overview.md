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

## Code location
Solution: `OrderManagementPlatform/OrderManagementPlatform.slnx`
- `ApiGateway/`, `ProductService/`, `InventoryService/`, `OrderService/`
- `Contracts/`: shared message and DTO contracts

## Related
- [[Order Saga]]
