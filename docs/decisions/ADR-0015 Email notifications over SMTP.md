---
tags: [adr, notification, messaging]
status: accepted
date: 2026-12-17
---
# ADR-0015: Email notifications over SMTP (Mailpit locally)

## Context
Customers should hear how their order ended. [[OrderService]] already publishes `order.confirmed` and `order.cancelled`, and since [[ADR-0013 Authentication with IdentityService and JWT]] those events carry the customer's email and the amount. Something has to turn them into emails, which means talking to a mail server that this project does not run in production.

Options for delivery:
1. **A mock sender** that only logs and records the email (like the mock payment gateway, [[ADR-0011 Mock payment service]]).
2. **Real SMTP, to Mailpit locally:** the same code would work with any SMTP provider (Amazon SES, SendGrid, …) by changing settings; locally, Mailpit accepts every email and shows it in a web inbox.
3. **A provider's HTTP API** (SES, SendGrid SDK): a new package and an account, even for local development.

For the SMTP client: `System.Net.Mail.SmtpClient` (in .NET, no package) or MailKit (a package; Microsoft recommends it for new code because `SmtpClient` lacks some modern protocol features).

## Decision
Option 2. [[NotificationService]] consumes `order.confirmed` and `order.cancelled` from its own queue (`notification-service`, the shared consumer from [[ADR-0008 Messaging library]]) and sends one email per event over SMTP:
- **Sender:** `INotificationSender`, with `SmtpNotificationSender` on `System.Net.Mail` (no new package). Settings in the `Smtp` section; Development points at Mailpit (`localhost:1025`, inbox at http://localhost:8025), added to `docker-compose.yml` as `axllent/mailpit:v1.35.1`.
- **Templates:** plain text plus simple HTML, written in code; values are HTML-encoded.
- **One email per order and kind:** each email is recorded in `notifications` with a unique index on (`order_id`, `type`). A repeated event finds the row already `Sent` and does nothing.
- **Failures:** a send that throws is recorded (`attempts`, `last_error`) and the event is retried through the retry queue. After the last attempt the row is `Failed` and the event is in `notification-service.dlq`.
- **Events without an email** (published before ADR-0013) cannot be retried into success: they go straight to the dead-letter queue.

## Consequences
- The same code sends real email once `Smtp` points at a provider; nothing else changes.
- Delivery is **at least once**: if the service stops after the mail server accepted an email but before the row is marked `Sent`, the email is sent again on redelivery. Exactly once would need the mail provider to deduplicate (for example by a message id), which plain SMTP does not offer.
- If MailKit becomes necessary (for example for OAuth2 or modern TLS options with a provider), only `SmtpNotificationSender` changes.
- The shared messaging library always runs an outbox publisher, so `notification_db` has an `outbox_messages` table that stays empty. Accepted rather than changing the library for one service.
- Not built: other channels (SMS, push), customer preferences or unsubscribe, emails for other events (shipping, refunds).

Related: [[NotificationService]], [[Messaging]], [[Order Saga]]
