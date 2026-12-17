---
tags: [service]
status: built
code: OrderManagementPlatform/CartService
---
# CartService

**Responsibility:** Each customer's shopping cart, and checkout: turning the cart into an order in [[OrderService]] ([[ADR-0014 Cart checkout through OrderService over HTTP]]).

## Owns
Database `cart_db` (login `cart`; see [[ADR-0001 Database per service]]).

| Table | Content |
|---|---|
| `carts` | One row per customer: `customer_id` (IdentityService user id, the key), `created_at`, `updated_at`, `xmin` (optimistic concurrency) |
| `cart_lines` | `id` (generated), `customer_id`, `product_id`, `quantity` (1–1000); one line per product (unique index) |

Only product ids and quantities are stored. Names and prices are read from [[ProductService]] each time the cart is shown, and OrderService prices the order again at checkout ([[ADR-0009 Order prices from ProductService]]).

Limits match OrderService's: at most 50 products, 1000 units per product.

## API
Base URL (local): `http://localhost:5120`; through the [[ApiGateway]]: `/api/cart`. Every endpoint works on the caller's own cart and needs a signed-in user ([[ADR-0013 Authentication with IdentityService and JWT]]). Details: [[API Index]].

| Method | Route | Result |
|---|---|---|
| GET | `/api/cart` | 200 cart (empty if nothing added yet) |
| POST | `/api/cart/items` | 200 cart; adds units (same product: added to its line) / 400 / 503 ProductService down |
| PUT | `/api/cart/items/{productId}` | 200 cart; sets the quantity (0 removes) |
| DELETE | `/api/cart/items/{productId}` | 200 cart / 404 not in the cart |
| DELETE | `/api/cart` | 204 |
| POST | `/api/cart/checkout` | 202 order from OrderService + `Location: /api/orders/{id}` / 400 / 503 |
| GET | `/health` | Database |

## Calls
- [[ProductService]] `GET /api/products/{id}`: to check a product exists and is sold before it is added, and to show names and prices.
- [[OrderService]] `POST /api/orders`: at checkout, with the customer's own token.

## Publishes events
- None.

## Consumes events
- None.

## Notes
- Without ProductService the cart is still shown (`productDetailsAvailable: false`, no prices), but nothing can be added.
- Checkout is not idempotent: see the double-submit note in [[ADR-0014 Cart checkout through OrderService over HTTP]].

Back to [[Overview]]
