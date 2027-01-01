# 8. Separate read-only database login for queries

**Status:** accepted

## Context
Most API requests only read. The same login that saves cases could also be used to change or delete them if a query path
had a bug or was attacked.

## Decision
Queries use a second database login that is only allowed to `SELECT`. Evaluation and status changes use the read/write
login.

## Alternatives rejected
- **One login for everything.** Simpler, but it relies on the code never making a mistake.
- **A read replica now.** It solves a load problem that has not been measured, and adds delay between writing and reading.

## Consequences
- The database itself refuses a write from the query path.
- The queries can move to a replica later by changing one connection string.
- The API still holds the read/write login for status changes, so this limits mistakes in queries. It does not protect
  against someone taking over the whole API process.
- There are two sets of credentials to manage.
