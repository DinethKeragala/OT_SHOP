---
tags: [architecture, saga, messaging]
status: planned
---
# Order saga

Coordinates an order across [[OrderService]], [[InventoryService]] and the Payment service using events over RabbitMQ.

```mermaid
sequenceDiagram
    participant O as OrderService
    participant I as InventoryService
    participant P as PaymentService
    O->>I: OrderCreated
    alt stock available
        I->>P: InventoryReserved
        alt payment ok
            P->>O: PaymentCompleted
            O->>O: Confirm order (OrderConfirmed)
        else payment failed
            P->>O: PaymentFailed
            O->>I: Release inventory
            O->>O: Cancel order (OrderCancelled)
        end
    else no stock
        I->>O: InventoryReservationFailed
        O->>O: Cancel order (OrderCancelled)
    end
```

## Events
`OrderCreated`, `InventoryReserved`, `InventoryReservationFailed`, `PaymentCompleted`, `PaymentFailed`, `OrderConfirmed`, `OrderCancelled`

## Reliability requirements
- Transactional outbox for publishing
- Idempotent consumers (duplicate delivery is expected)
- Retries and dead-letter queues

## Status
[[InventoryService]] already offers reserve, commit and release as idempotent HTTP operations per order ([[ADR-0005 Stock reservation model]]). The saga consumers will call the same code.

## Open questions
- Orchestration (OrderService drives) or choreography (services react)?
- Reservation timeout and expiry handling
- The README's event list has no message for "release inventory" after `PaymentFailed`. Options: a `ReleaseInventory` command from [[OrderService]], or [[InventoryService]] releasing when it sees `OrderCancelled`.
- When does a reservation become a real stock deduction? The likely trigger is `OrderConfirmed`, but the README does not say.
