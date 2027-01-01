# 7. Readiness checks Postgres, not Kafka

**Status:** accepted

## Context
An orchestrator stops sending traffic to an instance that reports "not ready". If every instance depends on the same
broker, a broker outage makes all of them unready at once.

## Decision
Readiness checks Postgres only. Liveness checks nothing external: it only shows that the process can respond.

## Alternatives rejected
- **Include Kafka.** The API does not use Kafka, so removing it from traffic would turn a delay in detection into an
  outage for the people investigating cases. The worker receives no traffic, so readiness would not help it either.
- **Check Postgres in liveness.** A database outage would restart every instance repeatedly and fix nothing.

## Consequences
- A Kafka outage does not show in the health endpoints. It has to be noticed through consumer lag and the age of pending
  outbox rows, which need metrics that do not exist yet.
