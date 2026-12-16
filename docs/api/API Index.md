---
tags: [api]
---
# API index

One section per service as endpoints are built. Each service also has a `.http` file next to its code for trying requests.

Errors use RFC 7807 problem details (`application/problem+json`): `400` for validation or business rule failures, `404` for unknown ids, `409` for conflicts.

## [[ProductService]]
Base URL (local): `http://localhost:5281`. OpenAPI: `/openapi/v1.json`. Swagger UI (Development only): `/swagger`.

### Product shape
```json
{
  "id": "349c26d5-c6e0-42f6-a007-fb1d309abdf4",
  "sku": "KB-001",
  "name": "Mechanical keyboard",
  "description": "Tenkeyless",
  "price": 89.90,
  "currency": "USD",
  "isActive": true,
  "createdAt": "2026-12-15T15:03:04.123456Z",
  "updatedAt": "2026-12-15T15:03:04.123456Z"
}
```

### Endpoints
| Method | Route | Body | Success | Errors |
|---|---|---|---|---|
| POST | `/api/products` | `{ sku, name, description?, price, currency? }` | 201 + product, `Location` header | 400, 409 duplicate SKU |
| GET | `/api/products/{id}` | | 200 product | 404 |
| GET | `/api/products/by-sku/{sku}` | | 200 product (SKU match ignores case) | 404 |
| GET | `/api/products` | query: `page` (1), `pageSize` (20, max 100), `search` (name or SKU, case-insensitive), `includeInactive` (false) | 200 `{ items, page, pageSize, totalCount }`, sorted by name | |
| PUT | `/api/products/{id}` | `{ name, description? }` | 200 product | 400, 404 |
| PUT | `/api/products/{id}/price` | `{ price, currency? }` | 200 product | 400, 404, 409 concurrent update |
| POST | `/api/products/{id}/deactivate` | | 204 | 404 |
| POST | `/api/products/{id}/activate` | | 204 | 404 |
| GET | `/health` | | 200 `Healthy` | 503 `Unhealthy` |

Rules: `price` > 0 with at most 2 decimals; `currency` is a 3-letter ISO 4217 code (default `USD`); SKU is stored trimmed and upper-cased.

## [[InventoryService]]
Base URL (local): `http://localhost:5174`. OpenAPI: `/openapi/v1.json`. Swagger UI (Development only): `/swagger`.

### Stock item shape
```json
{
  "productId": "3f0c2a6e-6c1a-4d5e-9a5b-1f2e3d4c5b6a",
  "onHand": 10,
  "reserved": 3,
  "available": 7,
  "createdAt": "2026-12-15T15:03:04.123456Z",
  "updatedAt": "2026-12-15T15:03:04.123456Z"
}
```

### Reservation shape
```json
{
  "id": "614f0810-3ae9-438e-9d0a-b7978f6aa9aa",
  "orderId": "7b8e9f10-1112-4314-9516-a7b8c9d0e1f2",
  "status": "Pending",
  "lines": [{ "productId": "3f0c2a6e-6c1a-4d5e-9a5b-1f2e3d4c5b6a", "quantity": 3 }],
  "expiresAt": "2026-12-15T15:18:04.123456Z",
  "createdAt": "2026-12-15T15:03:04.123456Z",
  "updatedAt": "2026-12-15T15:03:04.123456Z"
}
```
`status`: `Pending`, `Committed`, `Released`, `Rejected`, `Expired`. `expiresAt` is null unless `Pending`.

Reserving over HTTP also sends the saga reply (`inventory.reserved` / `inventory.reservation-failed`). The same operations are available as RabbitMQ commands ([[Messaging]]).

### Endpoints
| Method | Route | Body | Success | Errors |
|---|---|---|---|---|
| POST | `/api/inventory/items` | `{ productId, quantity }` (quantity >= 0) | 201 + stock item, `Location` header | 400, 409 already exists |
| GET | `/api/inventory/items/{productId}` | | 200 stock item | 404 |
| GET | `/api/inventory/items?productIds=a&productIds=b` | | 200 array of stock items, sorted by product id; unknown ids left out | 400 none or more than 100 |
| POST | `/api/inventory/items/{productId}/adjustments` | `{ delta }` (non-zero; negative cannot go below reserved) | 200 stock item | 400, 404 |
| POST | `/api/inventory/reservations` | `{ orderId, lines: [{ productId, quantity }] }` (1–100 lines, quantity >= 1; same product lines are merged) | 201 + reservation, `Location` header; 200 + existing reservation on repeat | 400, 409 insufficient stock (`shortfalls`), 409 same order with different lines |
| GET | `/api/inventory/reservations/{orderId}` | | 200 reservation | 404 |
| POST | `/api/inventory/reservations/{orderId}/commit` | | 204 (repeat is a no-op) | 404, 409 released or rejected |
| POST | `/api/inventory/reservations/{orderId}/release` | | 204 (repeat or rejected is a no-op) | 404, 409 committed |
| GET | `/health` | | 200 `Healthy` (200 `Degraded` if RabbitMQ is unreachable) | 503 `Unhealthy` |

Insufficient stock response (409):
```json
{
  "title": "Insufficient stock",
  "status": 409,
  "detail": "Not enough stock to reserve order ... Nothing was reserved.",
  "shortfalls": [{ "productId": "...", "requested": 9, "available": 3 }]
}
```
`shortfalls` is empty when a repeated request hits a reservation that was rejected earlier.

## [[OrderService]]
Base URL (local): `http://localhost:5074`. OpenAPI: `/openapi/v1.json`. Swagger UI (Development only): `/swagger`.

### Order shape
```json
{
  "id": "019b28f0-8c2e-7a31-9f0e-3b1c2d4e5f60",
  "status": "AwaitingPayment",
  "lines": [
    { "productId": "3f0c2a6e-6c1a-4d5e-9a5b-1f2e3d4c5b6a", "sku": "KB-001", "productName": "Mechanical keyboard",
      "unitPrice": 89.90, "quantity": 2, "lineTotal": 179.80 }
  ],
  "total": 179.80,
  "currency": "USD",
  "cancellationReason": null,
  "paymentId": null,
  "createdAt": "2026-12-17T10:00:00.123456Z",
  "updatedAt": "2026-12-17T10:00:01.234567Z"
}
```
`status`: `AwaitingStock` → `AwaitingPayment` → `Confirmed`, or `Cancelled` (with `cancellationReason`). The saga runs asynchronously, so poll the order.

### Endpoints
| Method | Route | Body | Success | Errors |
|---|---|---|---|---|
| POST | `/api/orders` | `{ lines: [{ productId, quantity }] }` (1–50 products, quantity 1–1000; same product lines are merged) | 202 + order (`AwaitingStock`), `Location` header | 400 unknown/inactive product, mixed currencies, invalid lines; 503 ProductService unavailable |
| GET | `/api/orders/{id}` | | 200 order | 404 |
| GET | `/api/orders` | query: `page` (1), `pageSize` (20, max 100), `status` | 200 `{ items, page, pageSize, totalCount }`, newest first | |
| GET | `/health` | | 200 `Healthy` (or `Degraded` without RabbitMQ) | 503 `Unhealthy` |

Prices, SKUs and names are read from ProductService when the order is placed and copied onto the lines ([[ADR-0009 Order prices from ProductService]]).

## [[PaymentService]]
Base URL (local): `http://localhost:5093`. OpenAPI: `/openapi/v1.json`. Swagger UI (Development only): `/swagger`. **Mock:** no real provider is called ([[ADR-0011 Mock payment service]]).

### Payment shape
```json
{
  "id": "01a28074-79e6-7f4c-969d-18e1fe2538ba",
  "orderId": "01a28074-6cc2-7c2c-a4da-220ed2591095",
  "amount": 600.00,
  "currency": "USD",
  "status": "Completed",
  "failureReason": null,
  "createdAt": "2026-12-17T10:00:03.123456Z"
}
```
`status`: `Completed` or `Failed` (with `failureReason`). Amounts above 1000 are declined by the mock gateway.

### Endpoints
| Method | Route | Body | Success | Errors |
|---|---|---|---|---|
| GET | `/api/payments/by-order/{orderId}` | | 200 payment | 404 no payment for that order |
| GET | `/health` | | 200 `Healthy` (or `Degraded` without RabbitMQ) | 503 `Unhealthy` |

Payments are created only by the `payment.process` command ([[Messaging]]); there is no endpoint to charge.
