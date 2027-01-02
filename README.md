# Fraud Rule Engine Service

![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![Kafka](https://img.shields.io/badge/Kafka-3.9-231F20?logo=apachekafka&logoColor=white)
![Postgres](https://img.shields.io/badge/PostgreSQL-16-4169E1?logo=postgresql&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)

Consumes categorized transaction events from Kafka, evaluates each transaction against a
configurable set of fraud rules, persists any resulting fraud case, and exposes a retrieval API
for querying, filtering, and reporting on those cases.

## Table of Contents

- [Overview](#overview)
- [Architecture](#architecture)
- [Tech Stack](#tech-stack)
- [Prerequisites](#prerequisites)
- [Quick Start (Docker)](#quick-start-docker)
- [Running Without Docker](#running-without-docker)
- [API Reference](#api-reference)
- [Testing](#testing)
- [Configuration](#configuration)
- [Roadmap & Known Trade-offs](#roadmap--known-trade-offs)

## Overview

| | |
|---|---|
| **Input** | `transaction-categorized-events` (Kafka) |
| **Output** | `fraud-case-raised-events` (Kafka) + queryable REST API |
| **Rules engine** | 9 independent, configurable fraud rules (see [Configuration](#configuration)) |
| **Storage** | PostgreSQL, with a read/write role split for least-privilege querying |
| **Auth** | JWT bearer tokens, with role-based access on write endpoints |

## Architecture

One codebase, two programs that share a database:

- **Worker** reads transactions from Kafka, runs the rules, saves cases and publishes events.
- **API** serves cases over REST. It never connects to Kafka, so it keeps working while the worker or Kafka is down.

```
Kafka (transaction-categorized-events)
        │
        ▼
KafkaConsumerWorker ── invalid message, or retries used up ──▶ dead-letter topic
        │
        ▼
MessageDispatcher ──▶ TransactionCategorizedMessageHandler ──▶ FraudEvaluationService (runs every IFraudRule)
                                                                      │
                                                                      ▼
                                      Postgres, ONE transaction: snapshot + fraud case + outbox row
                                                 │                                  │
                                                 ▼                                  ▼
                                      REST API (read-only role)      OutboxRelayWorker ──▶ Kafka (fraud-case-raised-events)
```

More detail: [architecture diagrams and failure table](docs/architecture.md) and
[decision records](docs/adr/README.md), which explain what was chosen, what was rejected and what it costs.

### Projects

| Project | Contains | May use |
|---|---|---|
| `src/FraudEngine.Domain` | The fraud rules, scoring and models. Packaged as `FraudEngine.Rules` | nothing but .NET |
| `src/FraudEngine.Application` | Use cases (evaluate, query), event contracts, validation | Domain |
| `src/FraudEngine.Infrastructure` | Postgres, Kafka consumer and producer, outbox, health checks | Application |
| `src/FraudEngine.Api` | REST API | Infrastructure |
| `src/FraudEngine.Worker` | Kafka consumer, outbox relay, database migrations | Infrastructure |

Tests fail if the rules or use cases start to depend on a database, broker or web library.

### Key design decisions

#### Rule engine (`FraudEngine.Domain/Rules`)

Nine independent, unit-testable rules (`IFraudRule`), each looking only at the current
transaction plus a bounded window of the account's recent history — no rule talks to Kafka or the
database directly.

`HIGH_VALUE` · `VELOCITY` · `STRUCTURING` · `IMPOSSIBLE_TRAVEL` · `UNUSUAL_HOUR` ·
`NEW_PAYEE_LARGE_TRANSFER` · `BLACKLISTED_MERCHANT` · `DUPLICATE` · `UNSUPPORTED_CURRENCY`

- Limits are saved in the database as numbered versions, with who changed them, when and why. A change applies
  within 30 seconds, without a restart, and every case records the version that raised it.
- The merchant blacklist has its own table, because it changes far more often.
- Every amount threshold is in one base currency (`BaseCurrency`, ZAR by default). Foreign amounts
  are converted with the configured `CurrencyRates` before comparison. The shipped rates are
  illustrative: set real ones per environment.
- A currency with no configured rate raises `UNSUPPORTED_CURRENCY` for manual review, rather than
  passing as clean.
- The unusual-hour window is local time in `UnusualHourTimeZone` (`Africa/Johannesburg` by default).
- `GET /api/v1/rules` lists every registered rule for transparency/auditing.

#### Messaging (`FraudEngine.Infrastructure/Kafka`)

- Consumes `transaction-categorized-events`, dispatches by the `event-type` header via an
  `MessageHandlerRegistry` (so adding a new inbound event type is just registering another
  `IMessageHandler`, no dispatcher changes).
- Invalid messages go straight to a dead-letter topic. Other failures are first retried in place
  with exponential backoff. Dead letters keep the original payload and headers, plus where the
  message came from and why it failed. If that publish also fails, the consumer goes back to the
  same message instead of moving on, so it is not lost.
- Kafka is at-least-once, so redelivery of an already-processed transaction is detected and
  answered from the existing result rather than being re-evaluated
  (`FraudEvaluationService.EvaluateAsync`).
- Raised fraud cases reach `fraud-case-raised-events` through a transactional outbox: the event is
  saved with the case and published afterwards, so a Kafka outage delays it but cannot lose it.
  Delivery is at-least-once, so consumers must de-duplicate on `FraudCaseId`.

#### Persistence (`FraudEngine.Infrastructure/Persistence`)

EF Core over Postgres, with a read/write split — the write path uses a normal role, the retrieval
API queries through a separate, least-privilege **read-only** Postgres role that can only ever
`SELECT` (see `scripts/init-db`).

## Using the rules in another project

The rules are also a package with no dependencies, so they can be used without Kafka or a database:

```csharp
var rules = RuleSet.Create(1, new FraudRuleOptions());
var result = rules.Evaluate(transaction, history);   // score, severity, reasons
```

See the [package guide](src/FraudEngine.Domain/README.md). To build the package and run a sample program that
installs it:

```bash
./scripts/run-sample.sh
```

## Tech Stack

| Layer | Technology |
|---|---|
| Runtime | .NET 10 / ASP.NET Core |
| Messaging | Apache Kafka 3.9 (KRaft mode) |
| Database | PostgreSQL 16, EF Core |
| Auth | JWT bearer (`dotnet user-jwts` for local dev) |
| Containerization | Docker, Docker Compose v2 |
| Testing | xUnit, Shouldly, Testcontainers |

## Prerequisites

- .NET 10 SDK
- Docker (with Compose v2)

## Quick Start (Docker)

### 1. Mint a local dev JWT (once)

The API requires a bearer token. `dotnet user-jwts` (built into the .NET SDK) generates one signed
with a throwaway, machine-local dev key — no real identity provider needed for local development.

```bash
dotnet user-jwts create --project src/FraudEngine.Api --name local-dev --audience http://localhost:8080 --role FraudAnalyst
```

Copy the printed `Token:` value — you'll pass it as `Authorization: Bearer <token>` on every
request below. Run every command in this README from the repo root.

### 2. Run everything in Docker

```bash
docker compose build
docker compose up -d
```

`docker compose build` is a genuine multi-stage build — it restores, builds, and publishes the
app *inside* the Docker build itself, so this works straight from a fresh clone with no host-side
.NET SDK step required (it does need normal outbound internet access to reach nuget.org during
the build, same as any .NET Dockerfile).

Behind a TLS-inspecting proxy? Drop its root CA into `certs/` (git-ignored) and the build will
trust it — see `certs/README.md`.

This starts Postgres, a single-node Kafka broker (KRaft mode), runs EF Core migrations via a
one-shot `migrate` service, and then starts the worker and the API on **http://localhost:8080**.

Optionally, browse Kafka topics/messages visually via [Kafka UI](https://github.com/provectus/kafka-ui)
on a separate `tools` profile:

```bash
docker compose --profile tools up -d kafka-ui   # then open http://localhost:8081
```

Check it's up:

```bash
curl http://localhost:8080/health/liveness
curl http://localhost:8080/health/readiness
curl http://localhost:8080/api/v1/rules -H "Authorization: Bearer <token>"
```

### 3. Feed it some transactions

```bash
./scripts/publish-sample-events.sh
```

Publishes five sample `transaction-categorized-event` messages (one clean, four fraud-triggering)
straight to Kafka. Watch them get evaluated:

```bash
docker compose logs -f worker
```

Then query the results:

```bash
curl "http://localhost:8080/api/v1/fraud-cases?minSeverity=high" -H "Authorization: Bearer <token>"
curl "http://localhost:8080/api/v1/fraud-cases/summary" -H "Authorization: Bearer <token>"
curl "http://localhost:8080/api/v1/fraud-cases/by-transaction/txn-blacklist-1" -H "Authorization: Bearer <token>"
```

Transitioning a case's status requires the `FraudAnalyst` role (already on the token minted
above) — any authenticated caller without that role gets a `403`:

```bash
curl -X PATCH "http://localhost:8080/api/v1/fraud-cases/<id>/status" \
  -H "Authorization: Bearer <token>" -H "Content-Type: application/json" \
  -d '{"status":"confirmed"}'
```

Swagger UI is at **http://localhost:8080/swagger** (non-Production environments only).

### 4. Tear down

```bash
docker compose down -v
```

## Running Without Docker

Postgres and Kafka still need to run somewhere, most simply from the same compose file:

```bash
docker compose up -d postgres kafka
dotnet run --project src/FraudEngine.Worker -- -m   # apply database migrations, then exit
dotnet run --project src/FraudEngine.Worker         # consumer and outbox relay, health checks on :5139
dotnet run --project src/FraudEngine.Api            # in a second terminal, API on http://localhost:5138
```

Use port `5138` instead of `8080` for `curl` and Swagger when running this way. The same token works:
`--audience` has to match `ValidAudiences` in the configuration, not the port. `Ctrl+C` stops each one.

## API Reference

All endpoints require a JWT bearer token (`Authorization: Bearer <token>`).

| Method | Endpoint | Description | Role required |
|---|---|---|---|
| `GET` | `/api/v1/rules` | List every registered fraud rule | any authenticated caller |
| `GET` | `/api/v1/fraud-cases` | List/filter fraud cases (account, customer, severity, status, rule, date range; paginated) | any authenticated caller |
| `GET` | `/api/v1/fraud-cases/{id}` | Get a single fraud case by ID | any authenticated caller |
| `GET` | `/api/v1/fraud-cases/by-transaction/{transactionId}` | Get the fraud case (if any) for a transaction | any authenticated caller |
| `GET` | `/api/v1/fraud-cases/summary` | Aggregate counts by severity/rule, for dashboards | any authenticated caller |
| `PATCH` | `/api/v1/fraud-cases/{id}/status` | Transition a case's investigation status | `FraudAnalyst` |
| `GET` | `/api/v1/rule-settings` | The limits in use and their version | any authenticated caller |
| `GET` | `/api/v1/rule-settings/versions`, `/versions/{n}` | History: who changed what, when and why | any authenticated caller |
| `POST` | `/api/v1/rule-settings/versions` | Change limits (saves a new version) | `FraudRiskManager` |
| `POST` | `/api/v1/rule-settings/versions/{n}/restore` | Go back to an older version | `FraudRiskManager` |
| `GET` | `/api/v1/merchant-blacklist` | Search the blacklist | any authenticated caller |
| `POST`, `DELETE` | `/api/v1/merchant-blacklist`, `/{id}` | Add or remove a merchant | `FraudRiskManager` |
| `GET` | `/health/liveness` | Liveness probe | none |
| `GET` | `/health/readiness` | Readiness probe (checks Postgres only, see below) | none |

Readiness deliberately ignores Kafka. During a broker outage the API can still serve cases from
Postgres, so taking every instance out of the load balancer would turn a delay into an outage.

A ready-to-import [Insomnia](https://insomnia.rest/) collection covering every endpoint above
(including a side-by-side 401-vs-200 auth demo) is available at
[`insomnia/fraud-rule-engine-service.insomnia.json`](insomnia/fraud-rule-engine-service.insomnia.json).

## Testing

```bash
dotnet test tests/FraudEngine.UnitTests          # no external dependencies
dotnet test tests/FraudEngine.IntegrationTests   # needs Docker: starts real Postgres and Kafka containers
```

- **Unit tests** cover every rule's boundaries, evaluation and redelivery, options validation, the
  controllers, and the consumer's retry, dead-letter and commit logic.
- **Architecture tests** (in the unit test project) keep the layers apart and prove that the API starts
  without Kafka or a database.
- **Integration tests** run the repositories and the outbox against real Postgres, and the full path
  from an incoming Kafka message to the published event, including a failing dead-letter publish.

## Configuration

| Settings | Where |
|---|---|
| Rule limits, currencies, blacklist | The database, changed through the API (below) |
| `RuleSettings:Initial` | The first version, saved by the migration step when the database has none. Ignored afterwards |
| `RuleSettings:RefreshIntervalSeconds`, `Kafka`, `Outbox` | `src/FraudEngine.Worker/appsettings.json` |
| `ConnectionStrings` | each program's `appsettings.json` |

Environment variables override the files. Settings are checked at startup, and a program with missing or
invalid settings exits with code 1.

### Changing a rule limit

Needs a token with the `FraudRiskManager` role. Create one with the command from the Quick Start, using
`--role FraudRiskManager`.

```bash
# 1. See the current settings and their version
curl http://localhost:8080/api/v1/rule-settings -H "Authorization: Bearer <token>"

# 2. Send only what changes, and the version you looked at
curl -X POST http://localhost:8080/api/v1/rule-settings/versions \
  -H "Authorization: Bearer <token>" -H "Content-Type: application/json" \
  -d '{"basedOnVersion":1,"reason":"Quarterly risk review","changes":{"highValueThreshold":40000}}'

# 3. Undo: save version 1 again, as a new version
curl -X POST http://localhost:8080/api/v1/rule-settings/versions/1/restore \
  -H "Authorization: Bearer <token>" -H "Content-Type: application/json" \
  -d '{"basedOnVersion":2,"reason":"Too many false alarms"}'
```

If someone else saved a version in the meantime, the API answers `409` and nothing is overwritten. `currencyRates` is
replaced as a whole, so send every rate.

## Roadmap & Known Trade-offs

- **Exchange rates are fixed in configuration.** Good enough to judge whether an amount is large,
  not for accounting. `ICurrencyConverter` is the place to plug in a live rate source.
- **One time zone for all customers** in the unusual-hour rule, not the customer's own location.
- **One person can change a limit alone.** Approval by a second person is not built.
- **No metrics or tracing yet.**
- **No replay tool for dead letters, and no clean-up of old outbox rows or account history.**
- **A managed identity provider** (e.g. Keycloak, Auth0, Cognito) instead of `dotnet user-jwts` —
  the app only depends on standard JWT bearer validation, so swapping the issuer is a
  configuration change, not a code change.
- **Secrets manager / IAM database auth** (e.g. AWS Secrets Manager, RDS IAM tokens) instead of
  plain connection strings.
