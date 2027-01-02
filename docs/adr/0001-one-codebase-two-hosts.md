# 1. One codebase, two programs

**Status:** accepted

## Context
Two very different jobs share one set of fraud rules and one database. Evaluating transactions is steady background
work whose parallelism is limited by the number of Kafka partitions. Serving the API follows how many people are
looking at cases. In one process, a slow consumer and a busy API compete for the same CPU, and deploying one restarts
the other.

## Decision
Keep one repository and one database, and build two programs:

- **Worker** consumes transactions, runs the rules, publishes events and owns database migrations.
- **Api** serves cases and never connects to Kafka.

The code is split into layers. `Domain` holds the rules and `Application` the use cases; neither may reference a
database, broker or web library. `Infrastructure` holds those details. Automated tests enforce both boundaries.

## Alternatives rejected
- **One process.** Simplest, and how this started, but the two jobs cannot be scaled or deployed separately.
- **Separate microservices, each with its own database.** Cases would have to be copied between them, adding delay and
  a new way to be inconsistent. No part has a different owner, so that cost buys nothing today.
- **A separate data service that owns the database, called by both programs.** It would hide the tables behind one API,
  which helps when several teams or systems need the data. Here only these two programs do. Every read and save would
  gain a network call, and one outage of that service would stop both programs.

## Consequences
- Each program scales on its own, and the API keeps answering while the worker or Kafka is down.
- Both programs share a schema, so a migration must work with the previous version of the code while a release rolls out.
- There are two images to build, scan and deploy.
