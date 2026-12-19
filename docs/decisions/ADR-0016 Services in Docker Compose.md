---
tags: [adr, infrastructure, docker]
status: accepted
date: 2026-12-18
---
# ADR-0016: Services in Docker Compose

## Context
Running the platform meant starting eight processes by hand, with [[IdentityService]] first. Docker Compose already ran the infrastructure ([[ADR-0012 One local PostgreSQL server]]). We want one command that starts everything, without losing the option to run and debug the services from Visual Studio.

## Decision
- **One Dockerfile** (`OrderManagementPlatform/Dockerfile`) for all services and the [[ApiGateway]], with the project name as the `SERVICE` build argument. The projects are built the same way, so separate files would be eight copies to keep in step.
- **The services are in `docker-compose.yml` under the `services` profile.** `docker compose up -d` still starts only the infrastructure; `docker compose --profile services up -d --build` starts everything.
- **Same host ports as `launchSettings.json`**, so URLs, `.http` files and Swagger links work either way. Inside the network every service listens on 8080.
- **Settings:** containers run as `Development` (migrations on startup, Swagger, seeded admin). Environment variables replace the `localhost` addresses.
- **Start order** comes from health checks on `/health`: infrastructure, then IdentityService, then the services that depend on it, then the gateway.
- **The signing key** ([[ADR-0013 Authentication with IdentityService and JWT]]) is in the `identity-keys` volume, never in an image.
- Containers run as the non-root `app` user.

## Consequences
- A service runs either in a container or in Visual Studio, not both: they use the same host port.
- Containers call each other by container address, so stopping one container and running that service in Visual Studio does not redirect the other containers to it.
- Both ways of running share the same databases, but have different signing keys: after switching, log in again.
- The services have no restart policy, so they do not take the ports when Docker Desktop starts.
- These are development settings. A deployment needs its own configuration, secrets and a migration step.

Related: [[Overview]]
