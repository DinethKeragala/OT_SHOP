---
tags: [adr]
status: accepted
date: 2026-12-15
---
# ADR-0001: Database per service

## Context
Services must be deployable and scalable independently. A shared database couples schemas and deployments.

## Decision
Each service has its own PostgreSQL database. Other services get its data only through its API or the events it publishes.

## Consequences
- Cross-service consistency needs the [[Order Saga]] and the outbox pattern rather than DB transactions.
- Some data is duplicated (for example, the product price is copied onto the order line when the order is placed).
- Reporting across services needs a separate read model.
