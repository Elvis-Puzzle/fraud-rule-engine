# Architecture

## The system and its neighbours

```mermaid
flowchart LR
    source[Transaction categorisation] -->|transaction-categorized-events| worker
    subgraph this[Fraud Rule Engine]
        worker[Worker<br/>evaluates transactions] --> db[(Postgres)]
        api[API<br/>serves cases] --> db
    end
    worker -->|fraud-case-raised-events| consumers[Alerts, case tools, other services]
    worker -->|messages that cannot be processed| dlq[[Dead-letter topic]]
    analyst[Fraud analyst] -->|cases| api
    manager[Risk manager] -->|limits and blacklist| api
```

## Projects and allowed dependencies

Arrows mean "may use". Tests fail if `Domain` or `Application` starts to use a database, broker or web library.

```mermaid
flowchart TD
    api[FraudEngine.Api] --> infra
    worker[FraudEngine.Worker] --> infra
    infra[FraudEngine.Infrastructure<br/>Postgres, Kafka, outbox] --> app
    app[FraudEngine.Application<br/>use cases, contracts] --> domain
    domain[FraudEngine.Domain<br/>fraud rules]
```

## One transaction, start to finish

```mermaid
sequenceDiagram
    participant K as Kafka
    participant W as Consumer
    participant R as Rules
    participant P as Postgres
    participant O as Outbox relay
    K->>W: transaction categorised
    W->>P: already processed? recent history?
    W->>R: evaluate all rules
    W->>P: save snapshot + case + event (one transaction)
    W->>K: commit offset
    O->>P: claim pending events
    O->>K: publish fraud case raised
    O->>P: mark as processed
```

## What happens when something fails

| Failure | Effect | Recovery |
|---|---|---|
| Worker stops | Detection is delayed; the API keeps working | Continues from the last committed offset |
| Worker crashes after saving, before committing | The message arrives again | Recognised by transaction ID, not evaluated twice |
| Kafka is down | No new cases; the API keeps working | Pending events are published when it returns |
| Postgres is briefly down | Messages are retried; the API reports "not ready" | Automatic if it returns within the retry time |
| Postgres is down for longer | Valid messages go to the dead-letter topic as `Transient` | They must be replayed |
| Invalid message | Goes to the dead-letter topic | Fix at the source, then replay |
| Rule settings cannot be refreshed | The worker keeps the last good settings and logs an error | Automatic at the next check |
| Two people change the settings at once | The second one is refused (409) | Read the current settings and try again |
| Invalid settings at startup | The program exits with code 1 | Fix the setting |

The reasons behind these choices are in the [decision records](adr/README.md).
