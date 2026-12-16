---
tags: [adr, payment, saga]
status: accepted
date: 2026-12-17
---
# ADR-0011: Mock payment service

## Context
The [[Order Saga]] needs a payment step. Without one, `payment.process` is never answered and every order is cancelled by the payment timeout ([[ADR-0010 Saga timeouts and reservation expiry]]). This project is for learning. A real provider (Stripe, PayPal, …) would add accounts, API keys, webhooks and a new technology, and it would teach little about the platform itself.

Options:
1. Remove the payment step, so orders are confirmed when stock is reserved.
2. Fake the payment inside OrderService.
3. Build PaymentService as a real saga participant, but with a fake gateway.

## Decision
Option 3. [[PaymentService]] is a normal service: its own database (`payment_db`), its own queue (`payment-service`), the shared outbox and consumer ([[ADR-0008 Messaging library]]), and the same message contracts as a real one would use.

Only the charge is fake. `IPaymentGateway` has one implementation, `MockPaymentGateway`. It waits a short delay (2 s) and then:
- declines amounts above a configured limit (`MockPaymentGateway:DeclineAmountsAbove`, default 1000);
- approves everything else.

The rule is deterministic, so both saga paths (confirm and compensate) can be tried by choosing the order total, and tests are repeatable. A random failure rate was rejected because it makes tests and demos flaky.

## Consequences
- The whole saga runs locally with no manual steps; the hand-published `payment.completed` workaround is no longer needed.
- OrderService does not change: it cannot tell the mock from a real service.
- A real provider can later replace `MockPaymentGateway` behind `IPaymentGateway` without changing messages or the saga.
- Not modelled: refunds, authorise/capture, payment methods, provider webhooks. A late `payment.completed` for a cancelled order is still only logged.
- The mock is registered in every environment. If a real gateway is added, the mock should be limited to Development and tests.

Related: [[Order Saga]], [[PaymentService]], [[ADR-0007 Order saga orchestration]]
