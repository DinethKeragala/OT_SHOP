---
tags: [adr, identity, security]
status: accepted
date: 2026-12-17
---
# ADR-0013: Authentication with IdentityService and JWT

## Context
No endpoint was authenticated, and orders had no customer. Carts, "my orders" and order emails all need to know who the caller is, and catalogue and stock changes should be limited to staff.

Options:
1. An external identity provider (Keycloak container, AWS Cognito). Full OpenID Connect, but a new technology to run and learn, and most of its features would go unused.
2. Our own [[IdentityService]] on ASP.NET Core Identity, issuing JWTs. Part of the existing stack (EF Core, PostgreSQL), no new infrastructure.

How the signature is checked:
- **HS256 (shared secret):** every service that checks tokens holds the secret, so every service could also create tokens.
- **RS256 (key pair):** only IdentityService holds the private key; the others need only the public key.

Where tokens are checked:
- **Only at the [[ApiGateway]]:** services trust whatever reaches them, so anything that can call a service directly (another container, a misrouted request) skips authentication.
- **In each service:** every service checks the signature and reads the roles itself.

## Decision
- [[IdentityService]] owns users, passwords and roles (`identity_db`), using ASP.NET Core Identity without cookies.
- **Access token:** a JWT signed with **RS256**. Claims: `sub` (user id), `email`, `role` (one claim per role), `jti`, `iss` = `otshop-identity`, `aud` = `otshop-api`. Lifetime **15 minutes**.
- **Public key:** IdentityService serves `/.well-known/jwks.json` and a minimal `/.well-known/openid-configuration`. Other services point ASP.NET Core's JwtBearer handler at IdentityService (`Authority`); it fetches and caches the keys. The `kid` header is the key's RFC 7638 thumbprint, so a new key is picked up automatically.
- **Refresh token:** 256 random bits, returned once and stored only as a SHA-256 hash. Lifetime **14 days**. Each use **rotates** it. Presenting a token that was already rotated (a replay), or two requests using the same token at once, **revokes its whole family** (every token descended from the same login). Logout revokes the family as well.
- **Roles:** `Customer` (everyone, given at registration) and `Admin` (catalogue, stock, users; sees all orders). They are seeded by the migration. A development admin is created from `SeedAdmin` in `appsettings.Development.json`.
- **Lockout:** 5 wrong passwords lock the account for 15 minutes. Login answers with the same 401 for a wrong password, an unknown email and a locked account.
- **Every service checks tokens itself.** The gateway only routes and passes the `Authorization` header on.
- **Signing key:** from `Jwt:PrivateKeyPem` or the file in `Jwt:PrivateKeyPath`. In Development the file (`IdentityService/keys/dev-signing-key.pem`, git-ignored) is created on first start. Elsewhere a missing key stops the service.

## Consequences
- Other services need no secret and no call to IdentityService per request: after the keys are cached, checking a token is local.
- A role change or logout does not end access tokens already issued: they run until they expire (at most 15 minutes). New roles appear at the next login or refresh. Accepted for short-lived tokens; a deny-list would add a call or a cache to every service.
- A client that sends two refresh requests at once with the same token is logged out. Clients must refresh one at a time.
- Rotating the signing key is manual: replace the key and restart. Tokens signed with the old key fail until users log in again. Serving two keys during a rollover is left for later.
- Not built: email confirmation, password reset, external logins, two-factor authentication.

Related: [[IdentityService]], [[ApiGateway]], [[ADR-0001 Database per service]]
