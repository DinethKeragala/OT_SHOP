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

    Identity --> IdentityDB[(Identity DB)]
    Product --> ProductDB[(Product DB)]
    Cart --> CartDB[(Cart DB)]
    Order --> OrderDB[(Order DB)]

    Order --> RabbitMQ[RabbitMQ Message Broker]

    RabbitMQ --> Inventory[Inventory Service]
    RabbitMQ --> Payment[Payment Service]
    RabbitMQ --> Notification[Notification Service]

    Inventory --> InventoryDB[(Inventory DB)]
    Payment --> PaymentDB[(Payment DB)]

    Inventory --> RabbitMQ
    Payment --> RabbitMQ

    Product --> Redis[(Redis Cache)]
    Cart --> Redis
```

### Services

| Service | Responsibility |
|---|---|
| API Gateway | Central entry point for client requests and request routing |
| Identity Service | User registration, authentication, and authorization |
| Product Service | Product catalogue and pricing management |
| Cart Service | Shopping cart operations |
| Order Service | Order creation and lifecycle management |
| Inventory Service | Stock management and inventory reservations |
| Payment Service | Payment processing and transaction management |
| Notification Service | Asynchronous customer notifications |

---

## Technology Stack

| Category | Technologies |
|---|---|
| Backend | C#, ASP.NET Core Web API |
| ORM | Entity Framework Core |
| Database | PostgreSQL |
| Caching | Redis |
| Message Broker | RabbitMQ |
| Messaging Abstraction | MassTransit (planned) |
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
RabbitMQ is used for asynchronous communication between services.

Planned domain events include:

- `OrderCreated`
- `InventoryReserved`
- `InventoryReservationFailed`
- `PaymentCompleted`
- `PaymentFailed`
- `OrderConfirmed`
- `OrderCancelled`

### 3. Distributed Transactions

The order processing workflow will implement the **Saga Pattern** to coordinate transactions across multiple services.

For example, if payment fails after inventory has been reserved, a compensating transaction releases the reserved inventory and cancels the order.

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

A typical order processing workflow:

```mermaid
sequenceDiagram
    participant C as Customer
    participant O as Order Service
    participant R as RabbitMQ
    participant I as Inventory Service
    participant P as Payment Service
    participant N as Notification Service

    C->>O: Place Order
    O->>O: Create Pending Order
    O->>R: Publish OrderCreated

    R->>I: OrderCreated
    I->>I: Reserve Inventory

    alt Inventory Available
        I->>R: InventoryReserved
        R->>P: InventoryReserved
        P->>P: Process Payment

        alt Payment Successful
            P->>R: PaymentCompleted
            R->>O: PaymentCompleted
            O->>O: Confirm Order
            O->>R: OrderConfirmed
            R->>N: OrderConfirmed
            N->>N: Send Notification
        else Payment Failed
            P->>R: PaymentFailed
            R->>O: PaymentFailed
            O->>R: Release Inventory
            O->>O: Cancel Order
        end
    else Inventory Unavailable
        I->>R: InventoryReservationFailed
        R->>O: InventoryReservationFailed
        O->>O: Cancel Order
    end
```

The workflow will be implemented with failure handling, message retries, idempotency, and compensating actions.

---

## Project Structure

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

- [ ] **Phase 1: Foundation**
  - [ ] Set up the development environment.
  - [ ] Create the initial service structure.
  - [ ] Configure Docker Compose.
  - [ ] Set up PostgreSQL and RabbitMQ.

- [ ] **Phase 2: Core Services**
  - [ ] Implement Identity Service.
  - [ ] Implement Product Service.
  - [ ] Implement Cart Service.
  - [ ] Implement Order Service.
  - [ ] Configure JWT authentication and authorization.

- [ ] **Phase 3: Event-Driven Architecture**
  - [ ] Integrate RabbitMQ.
  - [ ] Implement event publishers and consumers.
  - [ ] Configure exchanges, queues, and routing keys.
  - [ ] Implement retry mechanisms and dead-letter queues.

- [ ] **Phase 4: Distributed Transactions**
  - [ ] Implement the Saga Pattern.
  - [ ] Implement inventory reservations.
  - [ ] Implement payment processing.
  - [ ] Implement compensating transactions.
  - [ ] Implement the Transactional Outbox Pattern.
  - [ ] Ensure idempotent message processing.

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

### Configure Environment Variables

Create a `.env` file using the provided `.env.example` template.

Configure database credentials, RabbitMQ settings, JWT secrets, and other required environment variables.

### Start the Application

```bash
docker compose up --build
```

> Local setup instructions and service endpoints will be expanded as the implementation progresses.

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

