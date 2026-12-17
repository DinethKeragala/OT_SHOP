---
tags: [service]
status: built
code: OrderManagementPlatform/ProductService
---
# ProductService

**Responsibility:** Product catalogue and pricing. The single source of truth for what a product is and what it costs now.

## Owns
Database `product_db` (PostgreSQL, on the shared local server; see [[ADR-0001 Database per service]] and [[ADR-0012 One local PostgreSQL server]]).

| Product field | Notes |
|---|---|
| `id` | Guid, assigned by the service |
| `sku` | Unique, trimmed and upper-cased, max 64 |
| `name` | Required, max 200 |
| `description` | Optional, max 2000 |
| `price` | `numeric(18,2)`, > 0, at most 2 decimals |
| `currency` | ISO 4217 code, default `USD` |
| `is_active` | Soft delete flag |
| `created_at`, `updated_at` | UTC |
| `xmin` | PostgreSQL row version, used for optimistic concurrency |

## API
Base route `/api/products`. Details and error codes: [[API Index]].

**Access:** reads (GET) are anonymous; every change needs the `Admin` role. Access tokens: [[ADR-0013 Authentication with IdentityService and JWT]]. `401` = no valid token, `403` = token without the needed role.

| Method | Route | Result |
|---|---|---|
| POST | `/api/products` | 201 + `Location` |
| GET | `/api/products/{id}` | 200 / 404 |
| GET | `/api/products/by-sku/{sku}` | 200 / 404 |
| GET | `/api/products?page=&pageSize=&search=&includeInactive=` | 200, paged |
| PUT | `/api/products/{id}` | 200 (name, description) |
| PUT | `/api/products/{id}/price` | 200 |
| POST | `/api/products/{id}/deactivate`, `/activate` | 204 |
| GET | `/health` | Health check (includes the database) |

## Publishes events
None yet. Candidates: `ProductCreated`, `ProductPriceChanged`, `ProductDeactivated`; they would let InventoryService create stock rows by itself and OrderService or CartService keep a local product copy ([[ADR-0009 Order prices from ProductService]]).

## Consumes events
None.

## Code structure
One project with folders ([[ADR-0002 Single-project layered service structure]]):
- `Domain/`: `Product` entity and its rules
- `Application/`: `ProductCatalogService` (use cases) and DTOs
- `Infrastructure/`: `ProductDbContext`, EF Core mapping, migrations, ProblemDetails exception handler
- `Controllers/`: `ProductsController` (thin)

Tests: `OrderManagementPlatform/tests/ProductService.UnitTests` (domain rules) and `ProductService.IntegrationTests` (HTTP API against real PostgreSQL via Testcontainers, see [[ADR-0003 Integration tests with Testcontainers]]).

## Running locally
Start [[IdentityService]] first: the API checks access tokens against its public key, and the `.http` file logs in before its other requests ([[ADR-0013 Authentication with IdentityService and JWT]]).

Docker: Docker Desktop with the WSL2 backend. The same engine serves PowerShell and the Ubuntu WSL shell, so the commands below work from either. Docker Desktop must be running.

1. Start the database from the repo root: `docker compose up -d postgres` (PostgreSQL 17 on `localhost:5433`, database `product_db`; see [[ADR-0012 One local PostgreSQL server]]).
2. Run the service: `dotnet run --project OrderManagementPlatform/ProductService --launch-profile http` (http://localhost:5281). Migrations are applied on startup in Development only.
3. Try requests in Swagger UI at http://localhost:5281/swagger (opens automatically with `dotnet run`; Development only) or with `ProductService/ProductService.http`. OpenAPI document: `/openapi/v1.json`.
4. Tests (Docker must be running): `dotnet test OrderManagementPlatform/OrderManagementPlatform.slnx`.

New migration: `dotnet ef migrations add <Name> --project ProductService --output-dir Infrastructure/Migrations` (from `OrderManagementPlatform/`; `dotnet-ef` is a local tool, restore with `dotnet tool restore`).

## Notes
- **Soft delete only.** Products are deactivated, never deleted, because past orders refer to them.
- **Price on orders.** [[OrderService]] copies the price and currency onto the order line when the order is placed; later price changes don't affect existing orders.
- **Concurrency.** Two updates racing on the same product: the second fails with 409 (`xmin` check).
- **Timestamps** are truncated to microseconds to match PostgreSQL precision.
- **Planned:** Redis read cache for product reads (README diagram, roadmap Phase 5).

Back to [[Overview]]
