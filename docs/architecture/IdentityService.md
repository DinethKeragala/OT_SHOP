---
tags: [service]
status: built
code: OrderManagementPlatform/IdentityService
---
# IdentityService

**Responsibility:** User accounts, passwords and roles. Issues the tokens every other service checks ([[ADR-0013 Authentication with IdentityService and JWT]]).

## Owns
- Users, password hashes, lockout state (ASP.NET Core Identity tables: `AspNetUsers`, `AspNetRoles`, `AspNetUserRoles`, …)
- Roles: `Customer`, `Admin` (seeded by the migration)
- Refresh tokens (`refresh_tokens`: hash only, family, expiry, revocation)
- The token signing key (RSA private key)

Database: `identity_db` (login `identity`).

## API
Base URL (local): `http://localhost:5101`. Details: [[API Index]].
- `POST /api/auth/register`, `POST /api/auth/login`, `POST /api/auth/refresh`, `POST /api/auth/logout`
- `GET /api/users/me` (any signed-in user)
- `GET /api/users`, `GET /api/users/{id}`, `PUT /api/users/{id}/roles` (Admin)
- `GET /.well-known/jwks.json`, `GET /.well-known/openid-configuration`: public signing key, for other services

## Tokens
| | Access token | Refresh token |
|---|---|---|
| Format | JWT, RS256 | 256 random bits, base64url |
| Lifetime | 15 min (`Jwt:AccessTokenLifetime`) | 14 days (`Jwt:RefreshTokenLifetime`) |
| Stored | No | SHA-256 hash only |
| Contents | `sub`, `email`, `role`, `jti`, `iss` = `otshop-identity`, `aud` = `otshop-api` | none |

Each refresh token works once. Using one again revokes every token of the same login (see the ADR).

## Publishes events
- None yet.

## Consumes events
- None.

## Notes
- Development: the signing key is created at `IdentityService/keys/dev-signing-key.pem` (git-ignored) on first start, and an admin `admin@otshop.local` / `Admin123!` is seeded from `SeedAdmin`.
- Other environments: set `Jwt:PrivateKeyPem` (or `Jwt:PrivateKeyPath`) and apply migrations as a deploy step.
- Password rules: at least 8 characters with an upper-case letter, a lower-case letter and a digit. 5 wrong passwords lock the account for 15 minutes.

Back to [[Overview]]
