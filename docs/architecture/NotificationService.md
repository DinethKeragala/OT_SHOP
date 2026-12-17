---
tags: [service]
status: built
code: OrderManagementPlatform/NotificationService
---
# NotificationService

**Responsibility:** Tells customers by email how their order ended: confirmed or cancelled ([[ADR-0015 Email notifications over SMTP]]).

## Owns
Database `notification_db` (login `notification`; see [[ADR-0001 Database per service]]).

**`notifications`**: one row per email.

| Field | Notes |
|---|---|
| `id` | Guid (version 7) |
| `order_id`, `type` | `OrderConfirmed` or `OrderCancelled`; unique together, so an order never gets the same email twice |
| `recipient`, `subject` | From the event; the email address is the one in the customer's token when the order was placed |
| `status` | `Pending` (not sent yet, or failed and waiting for a retry), `Sent`, `Failed` (every attempt failed) |
| `attempts`, `last_error` | Send attempts so far and the last error |
| `created_at`, `sent_at` | UTC |

**`outbox_messages`**: required by the shared messaging library; always empty, since this service publishes nothing.

## API
Base URL (local): `http://localhost:5130`; through the [[ApiGateway]]: `/api/notifications`. Details: [[API Index]].

| Method | Route | Result |
|---|---|---|
| GET | `/api/notifications?orderId=` | 200 emails for that order (`Admin`) / 400 without `orderId` |
| GET | `/health` | Database + RabbitMQ (`Degraded` without the broker) |

Emails are only sent from events; there is no endpoint to send one.

## Publishes events
- None.

## Consumes events
Queue `notification-service` ([[Messaging]]):
- `order.confirmed` → "Your order … is confirmed", with the amount charged.
- `order.cancelled` → "Your order … was cancelled", with the reason.

An event without `customerEmail` (published before [[ADR-0013 Authentication with IdentityService and JWT]]) goes straight to `notification-service.dlq`.

## Notes
- Development: emails go to Mailpit (`docker compose up -d mailpit`); read them at http://localhost:8025.
- A failed send is retried by the shared consumer (default 5 attempts, 5 s apart), then the row is `Failed` and the event is in the dead-letter queue.
- Delivery is at least once: a crash right after sending can send the email a second time.

Back to [[Overview]]
