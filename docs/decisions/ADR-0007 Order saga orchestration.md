---
tags: [adr, saga, messaging]
status: accepted
date: 2026-12-17
---
# ADR-0007: Order saga by orchestration

Answers the "orchestration or choreography" open question in [[Order Saga]].

## Context
Placing an order spans [[OrderService]], [[InventoryService]] and the Payment service; each owns its own database ([[ADR-0001 Database per service]]). The steps can be coordinated two ways:
- **Choreography:** each service reacts to the previous service's event (`OrderCreated` → Inventory → `InventoryReserved` → Payment → …). This is how the README's workflow diagram is drawn.
- **Orchestration:** one service holds the state of the process and tells the others what to do with commands, reacting to their replies.

## Decision
**Orchestration, with OrderService as the orchestrator.**
- OrderService keeps the saga state on the order (for example `AwaitingStock`, `AwaitingPayment`, `Confirmed`, `Cancelled`).
- It sends **commands** to the service that owns the data: `inventory.reserve`, `payment.process`, `inventory.commit`, `inventory.release`.
- The other services reply with **events** (`inventory.reserved`, `inventory.reservation-failed`, `payment.completed`, `payment.failed`). They do not know about each other or about the saga.
- When the saga ends, OrderService publishes `order.confirmed` or `order.cancelled` for anyone interested (for example Notification).
- Compensation is decided in one place: after `payment.failed`, OrderService sends `inventory.release` and cancels the order. After `payment.completed`, it sends `inventory.commit` and confirms the order.

The message flow is in [[Order Saga]]; the message list is in [[Messaging]].

## Alternatives considered
| Option | Why not |
|---|---|
| Choreography | No central place shows where an order is or decides compensation; the flow is spread over several services and harder to follow and debug. Inventory and Payment would depend on each other's events. |

## Consequences
- The whole flow can be read in OrderService; Inventory and Payment stay simple command handlers.
- OrderService is more complex and on the path of every order. If it is down, orders wait in queues; nothing is lost.
- The README's original workflow diagram (and its event list with `OrderCreated`) was choreography-shaped; it has been updated to this flow. Under orchestration Inventory receives `inventory.reserve`, not `OrderCreated`, and Payment is triggered by `payment.process` from OrderService, not by `InventoryReserved`. `OrderCreated` is not needed by any service for now.
- The open questions "which message releases inventory" and "what commits a reservation" are answered: `inventory.release` and `inventory.commit` commands from OrderService.
