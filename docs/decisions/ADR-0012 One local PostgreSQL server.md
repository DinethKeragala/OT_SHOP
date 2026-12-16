---
tags: [adr, infrastructure, database]
status: accepted
date: 2026-12-17
---
# ADR-0012: One local PostgreSQL server

Replaces the "one container per database" point in [[ADR-0004 PostgreSQL and RabbitMQ]]. [[ADR-0001 Database per service]] still holds.

## Context
Locally, every service had its own PostgreSQL container on its own host port (5433–5436). With four services that meant four containers and four ports to remember, and four connections to set up in a database tool. ADR-0001 asks for a separate *database* per service, not a separate server.

## Decision
`docker-compose.yml` runs **one** PostgreSQL 17 container, `postgres`, on `localhost:5433`. When its volume is first created, `docker/postgres/init-databases.sql` creates:

| Database | Login (dev) | Service |
|---|---|---|
| `product_db` | `product` / `product` | [[ProductService]] |
| `inventory_db` | `inventory` / `inventory` | [[InventoryService]] |
| `order_db` | `order` / `order` | [[OrderService]] |
| `payment_db` | `payment` / `payment` | [[PaymentService]] |

Each login owns its database, and `CONNECT` is revoked from everyone else, so a service's login cannot open another service's database. The admin login `postgres` / `postgres` can see all of them (for database tools only; services never use it).

## Consequences
- One port and one connection in a database tool; pick the database by name.
- Ownership stays separate: PostgreSQL cannot query across databases without extensions, and the logins are kept apart.
- All databases share one server: same version, same memory and CPU, and they stop and start together. Resetting one database means dropping and recreating it by hand rather than deleting its volume.
- The init script runs only for a new, empty volume. A new service's database must be added to the script **and** created by hand in an existing volume (or the volume recreated).
- Production is not affected: each service can still get its own server; only connection strings differ.
- Integration tests are not affected: Testcontainers starts its own throwaway server per test run ([[ADR-0003 Integration tests with Testcontainers]]).

Related: [[Overview]]
