---
tags: [adr, cart, order]
status: accepted
date: 2026-12-17
---
# ADR-0014: Cart checkout through OrderService over HTTP

## Context
[[CartService]] holds what a customer intends to buy; [[OrderService]] owns orders. Checkout turns one into the other. Options:

1. **The client places the order:** it reads the cart, calls `POST /api/orders` itself, and CartService clears the cart when it sees `order.confirmed`. No dependency between the services, but two calls for the client, and the cart would only empty once the saga finished (or never, for a cancelled order).
2. **CartService publishes a "checkout requested" message** for OrderService. Asynchronous, but OrderService prices orders synchronously and returns 400 for bad lines (inactive product, mixed currencies); the customer would learn that only later.
3. **CartService calls OrderService over HTTP** with the customer's token, and empties the cart when the order is accepted.

## Decision
Option 3. `POST /api/cart/checkout`:
- reads the cart; an empty cart is `400` and OrderService is not called;
- sends the lines to OrderService `POST /api/orders` with the caller's own `Authorization` header, so the order belongs to the customer and OrderService checks the token as for any client ([[ADR-0013 Authentication with IdentityService and JWT]]);
- on `202`, takes the **ordered units** out of the cart and returns OrderService's order with `202` and `Location: /api/orders/{id}` (relative, so it works through the [[ApiGateway]]);
- on `4xx` (for example a product discontinued since it was added), passes OrderService's problem details back unchanged and keeps the cart;
- on `5xx`, timeout or no connection, answers `503` and keeps the cart.

Only the ordered units leave the cart, not the whole cart: something added in another tab while the checkout was running stays. If the cart changed at the same moment (optimistic concurrency), the removal is retried; if it still fails, the order stands and a warning is logged.

Prices are never stored in the cart. The cart shows current prices from [[ProductService]] for display, and OrderService prices the order again at placement ([[ADR-0009 Order prices from ProductService]]).

## Consequences
- One call for the client, and checkout errors (bad lines, OrderService down) come back immediately.
- CartService depends on OrderService being up for checkout (only for checkout: viewing and editing the cart do not need it). Viewing the cart also works without ProductService, just without names and prices.
- **Double submit:** checkout is not idempotent. If OrderService accepts the order but the answer is lost (timeout), the customer sees `503` with the cart still full, and checking out again places a second order. The same happens if two checkouts run at once. An `Idempotency-Key` header (stored with the order in OrderService) would close this gap; not built yet.
- The cart empties when the order is **accepted**, not when it is confirmed. A cancelled order (no stock, payment declined) does not put the items back.

Related: [[CartService]], [[OrderService]], [[Order Saga]]
