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

## [[OrderService]]
