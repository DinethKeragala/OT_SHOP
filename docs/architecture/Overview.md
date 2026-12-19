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
| [[PaymentService]] | Payments (mock gateway, [[ADR-0011 Mock payment service]]) |
| [[IdentityService]] | Users, passwords, roles, refresh tokens, the token signing key |
| [[CartService]] | Each customer's cart (product ids and quantities only) |
| [[NotificationService]] | Record of every email sent about an order |

No service reads or writes another service's database. See [[ADR-0001 Database per service]].

## Service ports (local)
| Service | URL |
|---|---|
| [[ProductService]] | http://localhost:5281 |
| [[InventoryService]] | http://localhost:5174 |
| [[OrderService]] | http://localhost:5074 |
| [[PaymentService]] | http://localhost:5093 |
| [[IdentityService]] | http://localhost:5101 |
| [[CartService]] | http://localhost:5120 |
| [[NotificationService]] | http://localhost:5130 |
| [[ApiGateway]] | http://localhost:5152 |

## How services talk
- **Asynchronously** over RabbitMQ for the [[Order Saga]] (OrderService ↔ InventoryService and PaymentService), and for its outcome (OrderService → NotificationService). See [[Messaging]].
- **Synchronously** over HTTP:
  - OrderService reads prices from ProductService when an order is placed ([[ADR-0009 Order prices from ProductService]]).
  - CartService reads products from ProductService, and places orders in OrderService at checkout with the customer's token ([[ADR-0014 Cart checkout through OrderService over HTTP]]).
- **Who is calling:** [[IdentityService]] issues signed JWTs; each service checks them with IdentityService's public key ([[ADR-0013 Authentication with IdentityService and JWT]]). Clients go through the [[ApiGateway]] (http://localhost:5152), which routes by path and does not check tokens.

## Current vs planned
The README describes the **target** system. The code today is a subset:

| | Target (README) | Code today |
|---|---|---|
| Services | Identity, Product, Cart, Order, Inventory, Payment, Notification | All of them (Payment is a mock) |
| Gateway | YARP API Gateway | `ApiGateway` (YARP, routes to every service) |
| Layout | `src/backend/Services/...`, `tests/backend/...` | `OrderManagementPlatform/<Service>/`, `OrderManagementPlatform/tests/` |
| Infrastructure | Docker Compose with all DBs, RabbitMQ, Redis | `docker-compose.yml` with one `postgres` server (a database per service), `rabbitmq` and `mailpit`; the services under the `services` profile |


## Code location
Solution: `OrderManagementPlatform/OrderManagementPlatform.slnx`
- `ApiGateway/`, `IdentityService/`, `CartService/`, `NotificationService/`, `ProductService/`, `InventoryService/`, `OrderService/`, `PaymentService/`
- `Contracts/`: message contracts shared by the services (see [[Messaging]])
- `Authentication/`: shared token checking for the services: `AddJwtAuthentication`, role names, reading the caller ([[ADR-0013 Authentication with IdentityService and JWT]])
- `Messaging/`: shared RabbitMQ library: outbox, consumer, retries, dead-lettering ([[ADR-0008 Messaging library]])
- `tests/`: `<Service>.UnitTests` and `<Service>.IntegrationTests` projects; `TestSupport` signs test access tokens
- Service internals: [[ADR-0002 Single-project layered service structure]]

Local infrastructure: `docker-compose.yml` at the repo root: one PostgreSQL server holding a separate database per service ([[ADR-0012 One local PostgreSQL server]]) and one RabbitMQ broker.

| Container | Host port | Notes |
|---|---|---|
| `postgres` | 5433 | Databases `product_db` ([[ProductService]]), `inventory_db` ([[InventoryService]]), `order_db` ([[OrderService]]), `payment_db` ([[PaymentService]]), `identity_db` ([[IdentityService]]), `cart_db` ([[CartService]]), `notification_db` ([[NotificationService]]); each service has its own login. Admin `postgres` / `postgres` for database tools. New databases go in `docker/postgres/init-databases.sql`. |
| `rabbitmq` | 5672 (AMQP), 15672 (management UI) | Dev login `otshop` / `otshop`; UI at http://localhost:15672 |
| `mailpit` | 1025 (SMTP), 8025 (web inbox) | Keeps every email [[NotificationService]] sends; read them at http://localhost:8025 ([[ADR-0015 Email notifications over SMTP]]) |

Start the infrastructure with `docker compose up -d`, or one container with `docker compose up -d <name>`.

Start the infrastructure and every service with `docker compose --profile services up -d --build` ([[ADR-0016 Services in Docker Compose]]). The services use the same host ports as in Visual Studio, so run them in one place or the other.

## Related
- [[Order Saga]]
- [[Messaging]]
