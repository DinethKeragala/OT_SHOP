---
tags: [adr, testing]
status: accepted
date: 2026-12-15
---
# ADR-0003: Integration tests with Testcontainers

## Context
Service behaviour depends on PostgreSQL features: unique indexes (duplicate SKU), `xmin` optimistic concurrency, `ILIKE` search, `numeric` precision. The EF Core InMemory provider and SQLite don't behave the same, so tests against them can pass while production fails.

## Decision
Integration tests run each service in memory with `WebApplicationFactory<Program>` against a **real, throwaway PostgreSQL container** started by `Testcontainers.PostgreSql` (same `postgres:17` image as `docker-compose.yml`). One container per test run, shared by the tests through an xUnit collection fixture; tests use unique data (for example unique SKUs) instead of resetting the database. Migrations are applied to the container at startup, so the tests also check the migrations.

## Consequences
- Tests match production database behaviour.
- **Docker must be running** to run integration tests, locally and in CI (GitHub Actions Linux runners have Docker).
- The first run pulls the image; later runs take a few seconds to start the container.
- New dependency: `Testcontainers.PostgreSql` (test projects only).
