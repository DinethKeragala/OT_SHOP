---
tags: [adr]
status: accepted
date: 2026-12-15
---
# ADR-0002: Single-project layered service structure

## Context
Each service must keep business logic apart from infrastructure (project rules), but the rules also ask to avoid unnecessary abstractions. [[ProductService]] is the first service built and sets the pattern for the others. Its domain is small (mostly catalogue CRUD with pricing rules).

## Decision
- Each service is **one project** with folders: `Domain/` (entities and rules, no framework references), `Application/` (use-case services and DTOs), `Infrastructure/` (EF Core DbContext, mappings, migrations, cross-cutting handlers), `Controllers/` (thin HTTP layer).
- Application services use the EF Core `DbContext` directly. **No repository or unit-of-work layer** over EF Core, which already provides both.
- Business rules live on the entity (for example `Product.ChangePrice`) and throw `DomainException`; an exception handler maps known exceptions to problem details.
- Tests go in separate projects under `OrderManagementPlatform/tests/` (`<Service>.UnitTests`, `<Service>.IntegrationTests`).

## Consequences
- Less ceremony: one csproj per service, easy navigation.
- Layer boundaries are by convention, not enforced by project references. Code review must keep `Domain/` free of EF Core and ASP.NET Core.
- A service whose domain grows complex can be split into separate projects later without changing its API.
- Application services can't be unit-tested without a database; their behaviour is covered by integration tests ([[ADR-0003 Integration tests with Testcontainers]]), and domain rules by unit tests.
