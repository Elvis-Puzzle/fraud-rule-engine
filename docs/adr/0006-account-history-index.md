# 6. History index on account, then time

**Status:** accepted

## Context
Every evaluation reads one account's recent transactions: `account_id = ? AND occurred_at >= ?`. It is the most
frequent query in the system.

## Decision
Use one index on `(account_id, occurred_at)`. The exact match comes first and the range second, so Postgres jumps to the
account and reads only the recent part.

## Alternatives rejected
Measured on 2.2 million rows with `EXPLAIN (ANALYZE, BUFFERS)`, for a typical account
(scripts in [`scripts/perf`](../../scripts/perf)):

| Index | Time | Pages read |
|---|---|---|
| none | 70 ms | 36,008 |
| `(occurred_at)` | 37 ms | 17,909 |
| `(occurred_at, account_id)` | 0.39 ms | 122 |
| `(account_id)` | 0.04 ms | 103 |
| **`(account_id, occurred_at)`** | **0.011 ms** | **5** |

## Consequences
- Reading history stays cheap as the table grows, because the cost follows the account's recent activity, not table size.
- It does not help a very busy account: the test account with 2,232 recent rows returns all of them with any index. That
  needs a different fix, such as counting in the database.
- Every insert also updates this index.
