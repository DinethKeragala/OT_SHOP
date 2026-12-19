# Order & Inventory Management Platform

A production-oriented distributed e-commerce backend built with **ASP.NET Core, PostgreSQL, RabbitMQ, Redis, Docker, and AWS**.

This project explores the design and implementation of a microservices-based application, focusing on distributed systems, event-driven communication, fault tolerance, database consistency, and cloud infrastructure.

The goal is to build a reliable order processing system that can handle concurrent purchases, inventory reservations, payment failures, and asynchronous communication between independently deployable services.

> **Project Status:** In Development 🚧

---

## Architecture Overview

The platform follows a microservices architecture in which each service owns a specific business responsibility and its own database.

### High-Level Architecture

```mermaid
flowchart TB
    Client[React Client] --> Gateway[API Gateway]

    Gateway --> Identity[Identity Service]
    Gateway --> Product[Product Service]
    Gateway --> Cart[Cart Service]
    Gateway --> Order[Order Service]
    Gateway -. admin APIs .-> Inventory & Payment & Notification

    Identity --> IdentityDB[(Identity DB)]
    Product --> ProductDB[(Product DB)]
    Cart --> CartDB[(Cart DB)]
    Order --> OrderDB[(Order DB)]

    Order -. prices at placement, HTTP .-> Product
    Cart -. product details, HTTP .-> Product
    Cart -. checkout, HTTP .-> Order

    Order -- commands --> RabbitMQ[RabbitMQ Message Broker]
    RabbitMQ -- replies --> Order

    RabbitMQ --> Inventory[Inventory Service]
    RabbitMQ --> Payment[Payment Service]
    RabbitMQ --> Notification[Notification Service]

    Inventory --> InventoryDB[(Inventory DB)]
    Payment --> PaymentDB[(Payment DB)]
    Notification --> NotificationDB[(Notification DB)]
    Notification -- email, SMTP --> Mail[Mail server]

    Inventory -- events --> RabbitMQ
    Payment -- events --> RabbitMQ

    Product -.-> Redis[(Redis Cache, planned)]
    Cart -.-> Redis
```

Every service checks the caller's access token itself, using the Identity Service's public key; the gateway only routes. Dotted arrows to Redis are planned (roadmap Phase 5).

### Services

| Service | Responsibility | Status |
|---|---|---|
| API Gateway | Central entry point for client requests and request routing | Built (YARP) |
| Identity Service | User registration, authentication, and authorization | Built |
| Product Service | Product catalogue and pricing management | Built |
| Cart Service | Shopping cart operations and checkout | Built |
| Order Service | Order creation and lifecycle management; orchestrates the order saga | Built |
| Inventory Service | Stock management and inventory reservations | Built |
| Payment Service | Payment processing and transaction management | Mock (fake gateway, no real provider) |
| Notification Service | Asynchronous customer notifications (order emails over SMTP) | Built |

---

## Technology Stack

| Category | Technologies |
|---|---|
| Backend | C#, ASP.NET Core Web API |
| ORM | Entity Framework Core |
| Database | PostgreSQL |
| Caching | Redis |
| Message Broker | RabbitMQ |
| Messaging Client | RabbitMQ.Client, with our own outbox, retries and dead-letter queues |
| API Gateway | YARP |
| Containerization | Docker, Docker Compose |
| Cloud Infrastructure | AWS |
| Infrastructure as Code | Terraform |
| Configuration Management | Ansible |
| CI/CD | GitHub Actions |
| Monitoring | Prometheus, Grafana |
| Observability | OpenTelemetry |
| Frontend | React, TypeScript |
| Testing | xUnit, integration testing tools |

---

## Key Engineering Concepts

This project is designed to explore practical distributed systems concepts rather than simply implement CRUD operations.

### 1. Microservices Architecture
- Independent service responsibilities.
- Database-per-service architecture.
- Inter-service communication.
- Service boundaries and API contracts.

### 2. Event-Driven Architecture
RabbitMQ is used for asynchronous communication between services. Two topic exchanges keep **commands** (an instruction to the one service that owns the data) apart from **events** (a fact that already happened, for any subscriber).

Commands, sent by the Order Service:

- `inventory.reserve`, `inventory.commit`, `inventory.release`
- `payment.process`

Events:

- `inventory.reserved`, `inventory.reservation-failed`, `inventory.reservation-expired`
- `payment.completed`, `payment.failed`
- `order.confirmed`, `order.cancelled`

### 3. Distributed Transactions

The order processing workflow implements the **Saga Pattern** with **orchestration**: the Order Service holds the state of each order and tells the other services what to do.

For example, if payment fails after inventory has been reserved, the Order Service sends a compensating command that releases the reserved inventory, and cancels the order. Timeouts make sure every order ends confirmed or cancelled, and reserved stock is never held forever.

### 4. Data Consistency and Reliability
- Transactional Outbox Pattern.
- Idempotent message processing.
- Duplicate message handling.
- Retry policies.
- Dead-letter queues.
- Optimistic concurrency control.

### 5. Performance and Resilience
- Redis caching.
- Database indexing and query optimization.
- Rate limiting.
- Circuit breakers.
- Health checks.
- Request timeouts.

### 6. Observability
- Distributed tracing.
- Structured logging.
- Application metrics.
- Centralized monitoring.
- Service health monitoring.

---

## Order Processing Workflow

A typical order processing workflow (the Order Service orchestrates; solid arrows are commands, dashed arrows are events):

```mermaid
sequenceDiagram
    participant C as Customer
    participant O as Order Service
    participant R as RabbitMQ
    participant I as Inventory Service
    participant P as Payment Service
    participant N as Notification Service

    C->>O: Place Order
    O->>O: Create order (AwaitingStock)
    O->>R: inventory.reserve
    R->>I: inventory.reserve
    I->>I: Reserve Inventory

    alt Inventory Available
        I-->>R: inventory.reserved
        R-->>O: inventory.reserved
        O->>R: payment.process
        R->>P: payment.process
        P->>P: Process Payment

        alt Payment Successful
            P-->>R: payment.completed
            R-->>O: payment.completed
            O->>R: inventory.commit
            O->>O: Confirm Order
            O-->>R: order.confirmed
            R-->>N: order.confirmed
            N->>N: Send Notification
        else Payment Failed
            P-->>R: payment.failed
            R-->>O: payment.failed
            O->>R: inventory.release (compensation)
            O->>O: Cancel Order
            O-->>R: order.cancelled
            R-->>N: order.cancelled
            N->>N: Send Notification
        end
    else Inventory Unavailable
        I-->>R: inventory.reservation-failed
        R-->>O: inventory.reservation-failed
        O->>O: Cancel Order
        O-->>R: order.cancelled
        R-->>N: order.cancelled
        N->>N: Send Notification
    end
```

The workflow is implemented with a transactional outbox, message retries, dead-letter queues, idempotent handlers, compensating actions and timeouts. Details: `docs/architecture/Order Saga.md` and `docs/architecture/Messaging.md`.

---

## Project Structure

> The tree below is the **target** layout. Today the code lives in `OrderManagementPlatform/`: one folder per service, `Contracts/` (message contracts), `Messaging/` (shared RabbitMQ library) and `tests/`. See `docs/architecture/Overview.md`.

```text
order-management-platform/
│
├── src/
│   │
│   ├── frontend/
│   │   ├── customer-app/
│   │   │   ├── src/
│   │   │   ├── public/
│   │   │   ├── package.json
│   │   │   └── vite.config.ts
│   │   │
│   │   └── admin-dashboard/
│   │       ├── src/
│   │       ├── public/
│   │       ├── package.json
│   │       └── vite.config.ts
│   │
│   ├── backend/
│   │   │
│   │   ├── ApiGateway/
│   │   │
│   │   ├── Services/
│   │   │   ├── IdentityService/
│   │   │   ├── ProductService/
│   │   │   ├── CartService/
│   │   │   ├── OrderService/
│   │   │   ├── InventoryService/
│   │   │   ├── PaymentService/
│   │   │   └── NotificationService/
│   │   │
│   │   └── Shared/
│   │       ├── Contracts/
│   │       └── Observability/
│   │
│   └── shared/
│       └── frontend/
│           └── ui-components/
│
├── tests/
│   ├── backend/
│   │   ├── UnitTests/
│   │   ├── IntegrationTests/
│   │   └── EndToEndTests/
│   │
│   └── frontend/
│       └── e2e/
│
├── infrastructure/
│   ├── docker/
│   ├── terraform/
│   └── ansible/
│
├── monitoring/
│   ├── prometheus/
│   └── grafana/
│
├── docs/
│   ├── architecture/
│   ├── api/
│   └── decisions/
│
├── .github/
│   └── workflows/
│
├── docker-compose.yml
├── .gitignore
├── .env.example
└── README.md
```

---

## Development Roadmap

- [x] **Phase 1: Foundation**
  - [x] Set up the development environment.
  - [x] Create the initial service structure.
  - [x] Configure Docker Compose.
  - [x] Set up PostgreSQL and RabbitMQ.

- [x] **Phase 2: Core Services**
  - [x] Implement Identity Service.
  - [x] Implement Product Service.
  - [x] Implement Cart Service.
  - [x] Implement Order Service.
  - [x] Configure JWT authentication and authorization.

- [x] **Phase 3: Event-Driven Architecture**
  - [x] Integrate RabbitMQ.
  - [x] Implement event publishers and consumers.
  - [x] Configure exchanges, queues, and routing keys.
  - [x] Implement retry mechanisms and dead-letter queues.

- [x] **Phase 4: Distributed Transactions**
  - [x] Implement the Saga Pattern.
  - [x] Implement inventory reservations.
  - [x] Implement payment processing (mock gateway).
  - [x] Implement compensating transactions.
  - [x] Implement the Transactional Outbox Pattern.
  - [x] Ensure idempotent message processing.

- [ ] **Phase 5: Performance and Resilience**
  - [ ] Integrate Redis.
  - [ ] Implement caching strategies.
  - [ ] Optimize database queries.
  - [ ] Implement circuit breakers and rate limiting.
  - [ ] Test service failure scenarios.

- [ ] **Phase 6: Observability**
  - [ ] Integrate OpenTelemetry.
  - [ ] Configure Prometheus.
  - [ ] Create Grafana dashboards.
  - [ ] Implement distributed tracing and structured logging.

- [ ] **Phase 7: CI/CD and Cloud Deployment**
  - [ ] Configure GitHub Actions.
  - [ ] Automate testing and Docker image builds.
  - [ ] Implement infrastructure using Terraform.
  - [ ] Deploy the application to AWS.
  - [ ] Configure HTTPS and monitoring.

- [ ] **Phase 8: Testing and Documentation**
  - [ ] Implement integration and end-to-end tests.
  - [ ] Perform load testing.
  - [ ] Document architectural decisions.
  - [ ] Complete security and reliability reviews.

---

## Running Locally

Local development will use Docker Compose to run the services and their infrastructure dependencies.

### Prerequisites

- .NET SDK
- Docker Desktop
- Git
- A code editor (Visual Studio or VS Code)

### Clone the Repository

```bash
git clone https://github.com/YOUR_USERNAME/order-management-platform.git

cd order-management-platform
```

### Start the Infrastructure

Docker Compose runs one PostgreSQL server (one database per service), the message broker and a local mail server. Local development credentials are in `docker-compose.yml` and `docker/postgres/init-databases.sql`:

```bash
docker compose up -d
```

| Container | Port | |
|---|---|---|
| `postgres` | 5433 | PostgreSQL 17 with `product_db`, `inventory_db`, `order_db`, `payment_db`, `identity_db`, `cart_db` and `notification_db`, each with its own login (admin: `postgres` / `postgres`) |
| `rabbitmq` | 5672, 15672 | RabbitMQ; management UI at http://localhost:15672 (`otshop` / `otshop`) |
| `mailpit` | 1025, 8025 | Local SMTP server: catches every email the Notification Service sends; inbox at http://localhost:8025 |

The database init script runs only when the `postgres-data` volume is first created. After a new database is added to `docker/postgres/init-databases.sql`, either recreate the volume (`docker compose down -v`, which deletes all local data) or run the new statements by hand, for example:

```bash
tail -n 3 docker/postgres/init-databases.sql | docker exec -i otshop-postgres psql -U postgres
```

### Run Everything in Docker

One command builds and starts the infrastructure, all the services and the gateway, in the right order (run it from the repo root):

```bash
docker compose --profile services up -d --build   # start, or rebuild after a code change
docker compose --profile services logs -f         # follow the logs
docker compose --profile services stop            # stop everything, keeping the data
```

The URLs are the same as in the next section. The services use the same ports as when they run from source, so stop the containers before running the services from Visual Studio or `dotnet run`:

```bash
docker compose --profile services stop
docker compose up -d   # infrastructure only
```

### Run the Services from Source

Start the Identity Service first: every other service checks access tokens against its public key. Each service applies its database migrations on startup in Development. Run each command in its own terminal:

```bash
dotnet run --project OrderManagementPlatform/IdentityService --launch-profile http     # http://localhost:5101
dotnet run --project OrderManagementPlatform/ProductService --launch-profile http      # http://localhost:5281
dotnet run --project OrderManagementPlatform/InventoryService --launch-profile http    # http://localhost:5174
dotnet run --project OrderManagementPlatform/OrderService --launch-profile http        # http://localhost:5074
dotnet run --project OrderManagementPlatform/PaymentService --launch-profile http      # http://localhost:5093
dotnet run --project OrderManagementPlatform/CartService --launch-profile http         # http://localhost:5120
dotnet run --project OrderManagementPlatform/NotificationService --launch-profile http # http://localhost:5130
dotnet run --project OrderManagementPlatform/ApiGateway --launch-profile http          # http://localhost:5152 (entry point for clients)
```

Swagger UI is at `/swagger` on each service, and each service folder has a `.http` file with example requests (each logs in first).

- **Identity:** the Identity Service seeds a development admin (`admin@otshop.local` / `Admin123!`) and creates a development signing key in `OrderManagementPlatform/IdentityService/keys/` (git-ignored) on first start.
- **Access:** reading products needs no token; changing products and stock, and reading payments and notifications, needs the `Admin` role; carts and orders need a signed-in user and are private to them.
- **Gateway:** clients call the API Gateway, which forwards `/api/...` paths to the right service (see `docs/architecture/ApiGateway.md`).
- **Payments are mocked:** no real provider is called; order totals up to 1000 are approved and larger ones declined, so both the confirm and the cancel path can be tried (see `docs/architecture/PaymentService.md`).
- **Emails** go to Mailpit: open http://localhost:8025.

### Try the Whole Flow

Everything goes through the gateway. With `curl` and `jq` in a bash shell:

```bash
GW=http://localhost:5152

# 1. Admin: log in, create a product and put 20 in stock.
ADMIN=$(curl -s $GW/api/auth/login -H 'Content-Type: application/json' \
  -d '{"email":"admin@otshop.local","password":"Admin123!"}' | jq -r .accessToken)
PRODUCT=$(curl -s $GW/api/products -H "Authorization: Bearer $ADMIN" -H 'Content-Type: application/json' \
  -d '{"sku":"KB-001","name":"Mechanical keyboard","price":89.90,"currency":"USD"}' | jq -r .id)
curl -s $GW/api/inventory/items -H "Authorization: Bearer $ADMIN" -H 'Content-Type: application/json' \
  -d "{\"productId\":\"$PRODUCT\",\"quantity\":20}"

# 2. Customer: register, log in, fill the cart.
curl -s $GW/api/auth/register -H 'Content-Type: application/json' \
  -d '{"email":"alice@example.com","password":"Passw0rd!"}'
ALICE=$(curl -s $GW/api/auth/login -H 'Content-Type: application/json' \
  -d '{"email":"alice@example.com","password":"Passw0rd!"}' | jq -r .accessToken)
curl -s $GW/api/cart/items -H "Authorization: Bearer $ALICE" -H 'Content-Type: application/json' \
  -d "{\"productId\":\"$PRODUCT\",\"quantity\":2}"

# 3. Check out: 202 with the order (AwaitingStock); the saga finishes it in the background.
ORDER=$(curl -s -X POST $GW/api/cart/checkout -H "Authorization: Bearer $ALICE" | jq -r .id)

# 4. A few seconds later the order is Confirmed, and the email is in Mailpit (http://localhost:8025).
curl -s $GW/api/orders/$ORDER -H "Authorization: Bearer $ALICE" | jq '{status, total, cancellationReason}'
```

Add 12 keyboards instead of 2 (a total above 1000) to see the cancel path: the mock payment declines it, the stock is released, the order is `Cancelled`, and a cancellation email arrives. The SKU must be new each time you run step 1.

### Run the Tests

Docker must be running: integration tests start throwaway PostgreSQL, RabbitMQ and Mailpit containers.

```bash
dotnet test OrderManagementPlatform/OrderManagementPlatform.slnx
```

---

## Engineering Goals

The primary objective is to gain practical experience with:

- Designing and implementing distributed systems.
- Building independently deployable backend services.
- Understanding synchronous and asynchronous communication.
- Managing data consistency across distributed services.
- Handling concurrency and failure scenarios.
- Automating infrastructure provisioning and deployment.
- Monitoring and debugging production-style applications.

---

## Learning References

