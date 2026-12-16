---
tags: [adr, orders, integration]
status: accepted
date: 2026-12-17
---
# ADR-0009: Order prices come from ProductService at placement time

## Context
[[ProductService]] owns names and prices. An order must record what the customer pays, and later price changes must not change existing orders ([[ADR-0001 Database per service]] already says the price is copied onto the order line). The client must not be trusted to send prices.

## Decision
- When an order is placed, [[OrderService]] calls ProductService over HTTP (`GET /api/products/{id}`, one request per distinct product, in parallel, 5 s timeout) through `IProductCatalog`.
- Unknown or inactive products → 400. All products must share one currency → otherwise 400.
- SKU, name and unit price are **copied onto the order line** and never change afterwards.
- If ProductService is down or times out → **503**, nothing is stored.
- Base URL from configuration `Services:ProductService`.

## Alternatives considered
| Option | Why not |
|---|---|
| Keep a local product copy in OrderService, filled from `ProductCreated` / `ProductPriceChanged` events | Placement would work while ProductService is down, but ProductService publishes no events yet and the copy can be stale. A good next step once product events exist. |
| Client sends the price | Cannot be trusted. |
| Price during the saga (asynchronously) | The customer would not see the total when placing the order. |

## Consequences
- Placing an order depends on ProductService being up (only placement; the saga does not).
- One HTTP request per product per order; fine for up to 50 lines. A batch endpoint in ProductService would reduce this.
- No retry or circuit breaker yet (README Phase 5); the client fails fast after 5 s.
- Tests replace `IProductCatalog` with a fake; the real client was checked end to end against ProductService.
