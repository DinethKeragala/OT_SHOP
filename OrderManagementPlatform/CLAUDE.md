# Project Instructions

## Project
Order & Inventory Management Platform.

## Technology Stack
- Backend: C#, ASP.NET Core, .NET 10
- Database: PostgreSQL, EF Core
- Messaging: RabbitMQ
- Cache: Redis
- API Gateway: YARP
- Frontend: React, TypeScript, Vite
- Infrastructure: Docker, AWS, Terraform, Ansible

## Architecture
- Use a microservices architecture.
- Each service owns its own database.
- ProductService owns product information and pricing.
- InventoryService owns stock quantities and reservations.
- OrderService owns order processing and lifecycle.
- Services communicate through well-defined APIs and events.
- Do not access another service's database directly.

## Development Rules
- Follow clean, maintainable C# practices.
- Keep controllers thin.
- Use dependency injection.
- Separate business logic from infrastructure concerns.
- Use DTOs for API communication.
- Write tests for important business logic.
- Avoid unnecessary abstractions and packages.

## AI Agent Rules
- Inspect relevant files before modifying them.
- Explain the proposed implementation before major changes.
- Work on one feature at a time.
- Do not modify unrelated files.
- Do not introduce new technologies without approval.
- Build and run relevant tests after implementation.
- Explain every important architectural decision.
- Never perform destructive Git operations without approval.
## Documentation
- Project docs live in the Obsidian vault at `docs/` (repo root). Conventions: `docs/CLAUDE.md`.
- When a change alters a service's API, events or data ownership, update its note in `docs/architecture/`.
- Record significant architectural decisions as ADRs in `docs/decisions/`.
