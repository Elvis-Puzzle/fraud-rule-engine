# 2. Detect fraud here, decide in the payment path

**Status:** accepted

## Context
This service learns about a transaction from an event published after it was categorised. By then the payment has
usually gone through.

## Decision
This service **detects**: it raises cases for people and other systems to act on. It does not approve or block payments.

## Alternatives rejected
- **Block payments from this service.** A Kafka consumer has no caller waiting for an answer, so there is nothing to
  refuse.
- **Add a synchronous "may this payment proceed?" endpoint now.** That makes this service part of every payment: it
  would need an agreed response time, and a policy for what happens when it is down. That is a different product with
  different guarantees.

## Consequences
- An outage delays detection. It never stops a payment.
- Blocking needs a separate, fast decision service in the payment path. It can reuse the rules, because they depend on
  neither Kafka nor the database, and it can use the cases raised here as one of its inputs.
