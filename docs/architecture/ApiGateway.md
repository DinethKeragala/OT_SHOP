---
tags: [service]
status: built
code: OrderManagementPlatform/ApiGateway
---
# ApiGateway

**Responsibility:** Single entry point for clients; routes requests to services (YARP).

## Owns
- Nothing. Route table only: `ReverseProxy` section of `appsettings.json` (routes) and `appsettings.Development.json` (service addresses).

## API
Base URL (local): `http://localhost:5152`.

| Path | Service |
|---|---|
| `/api/auth/**`, `/api/users/**` | [[IdentityService]] (5101) |
| `/api/products/**` | [[ProductService]] (5281) |
| `/api/inventory/**` | [[InventoryService]] (5174) |
| `/api/orders/**` | [[OrderService]] (5074) |
| `/api/cart/**` | [[CartService]] (5120) |
| `/api/payments/**` | [[PaymentService]] (5093) |
| `/api/notifications/**` | [[NotificationService]] (5130) |
| `/health` | The gateway itself |

Anything else is `404`. Path, query, body and headers (including `Authorization`) are passed on unchanged; YARP adds `X-Forwarded-*` headers. A service that is down gives `502`.

## Publishes events
-

## Consumes events
-

## Notes
- **No token checks here.** Each service checks the access token itself ([[ADR-0013 Authentication with IdentityService and JWT]]); the gateway only routes.
- IdentityService's `/.well-known/*` is not routed: services read it directly.
- Not yet: rate limiting, CORS, request timeouts, several instances per service (roadmap Phase 5).

Back to [[Overview]]
