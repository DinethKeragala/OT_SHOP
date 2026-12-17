---
tags: [architecture, saga, messaging]
status: built
---
# Order saga

Coordinates an order across [[OrderService]], [[InventoryService]] and [[PaymentService]] over RabbitMQ. **Orchestrated by OrderService** ([[ADR-0007 Order saga orchestration]]): it sends commands and reacts to the replies; the other services never talk to each other. Message formats and names: [[Messaging]].

```mermaid
sequenceDiagram
    participant O as OrderService (orchestrator)
    participant I as InventoryService
    participant P as PaymentService
    O->>O: Create order (AwaitingStock)
    O->>I: inventory.reserve
    alt stock available
        I-->>O: inventory.reserved
        O->>O: AwaitingPayment
        O->>P: payment.process
        alt payment ok
            P-->>O: payment.completed
            O->>I: inventory.commit
            O->>O: Confirm order, publish order.confirmed
        else payment failed
            P-->>O: payment.failed
            O->>I: inventory.release (compensation)
            O->>O: Cancel order, publish order.cancelled
        end
    else no stock
        I-->>O: inventory.reservation-failed
        O->>O: Cancel order, publish order.cancelled
    end
```

Solid arrows are commands (`otshop.commands`), dashed arrows are reply events (`otshop.events`).

## Messages
Commands: `inventory.reserve`, `inventory.commit`, `inventory.release`, `payment.process`.
Events: `inventory.reserved`, `inventory.reservation-failed`, `inventory.reservation-expired`, `payment.completed`, `payment.failed`, `order.confirmed`, `order.cancelled`.

Order states and transitions: [[OrderService]].

## Timeouts
[[ADR-0010 Saga timeouts and reservation expiry]]:
- OrderService cancels an order that waits more than 5 min for stock or 10 min for payment, and sends `inventory.release`.
- InventoryService releases a pending reservation after 15 min (safety net) and tells OrderService with `inventory.reservation-expired`.

## Reliability
- Transactional outbox for every message sent ([[ADR-0008 Messaging library]]).
- Idempotent handlers: one reservation per order in Inventory; the order's state decides in OrderService, so duplicates and late replies are ignored.
- Retries with delay, then dead-letter queues.
- Optimistic concurrency on orders and stock rows.

## Status
- Built: contracts, messaging library, [[InventoryService]] consumers and expiry, [[OrderService]] orchestrator with timeouts, and a mock [[PaymentService]] ([[ADR-0011 Mock payment service]]). Checked end to end with all four services: an order total of 1000 or less is `Confirmed`; a larger total is declined, the order is `Cancelled` and its stock released.
- After the saga: `order.confirmed` / `order.cancelled` carry the customer and amount, and [[NotificationService]] emails the customer ([[ADR-0015 Email notifications over SMTP]]). Orders usually start from [[CartService]] checkout ([[ADR-0014 Cart checkout through OrderService over HTTP]]).

## Open questions
- Refunds: what happens when `payment.completed` arrives for an order already cancelled (logged as an error today). The mock PaymentService has no refunds.
- Idempotent order placement: a client retrying `POST /api/orders`, or a cart checkout retried after a timeout, creates a second order (`Idempotency-Key` planned).
