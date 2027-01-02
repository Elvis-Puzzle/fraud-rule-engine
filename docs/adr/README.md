# Architecture decision records

Each record explains one decision: the problem, what was chosen, what was rejected, and what it costs.
A decision that changes gets a new record that replaces the old one; old records are not rewritten.

| # | Decision | Revisit when |
|---|---|---|
| [1](0001-one-codebase-two-hosts.md) | One codebase, two programs (API and worker) | Different teams own the parts |
| [2](0002-detect-here-decide-in-the-payment-path.md) | Detect fraud here, block payments elsewhere | A payment must wait for an answer |
| [3](0003-transactional-outbox.md) | Save events with the case, publish afterwards | Many services need the same change stream |
| [4](0004-retry-in-place-then-dead-letter.md) | Retry in place, then dead-letter | Retries hold up healthy messages too often |
| [5](0005-base-currency-and-unknown-currencies.md) | One base currency; unknown currencies raise a case | Rates must be accurate, not indicative |
| [6](0006-account-history-index.md) | History index on account, then time | The history query changes shape |
| [7](0007-readiness-checks-the-database-only.md) | Readiness checks Postgres, not Kafka | The API starts to depend on Kafka |
| [8](0008-read-only-database-role.md) | Separate read-only database login for queries | A read replica is added |
| [9](0009-versioned-rule-settings.md) | Rule settings in the database, as versions | 30 seconds is too slow, or changes need approval |
| [10](0010-rules-as-a-library.md) | Publish the rules as a dependency-free library | Users are not on .NET, or need changes at once |
