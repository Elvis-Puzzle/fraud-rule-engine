# 3. Save events with the case, publish afterwards

**Status:** accepted

## Context
Raising a case means writing to Postgres and telling other systems through Kafka. The two share no transaction. A crash
between them leaves either a case nobody hears about or an event for a case that does not exist.

## Decision
Save the event in an `outbox_messages` table in the same database transaction as the case. A background relay in the
worker publishes pending rows and marks them processed. Rows are claimed with `FOR UPDATE SKIP LOCKED`, so several
workers can run without publishing the same row at the same time.

## Alternatives rejected
- **Publish directly after saving.** A crash or broker outage at the wrong moment loses the event.
- **Change data capture (for example Debezium).** Reads the database log, so there is no polling, but it adds a platform
  to run and monitor. Not worth it for one table in one service.
- **Kafka transactions.** They cover Kafka only, not Postgres.

## Consequences
- A broker outage delays events but does not lose them.
- Delivery is **at least once**: a crash after publishing but before marking the row repeats the event. Consumers must
  de-duplicate on `FraudCaseId`.
- Polling adds up to half a second of delay when idle, and processed rows still need a clean-up job.
- With several workers, events can be published out of order. Each event is complete by itself, so order does not matter
  today.
