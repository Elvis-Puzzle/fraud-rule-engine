# 10. Publish the rules as a library

**Status:** accepted

## Context
Other teams may need the same fraud checks. The rules could only be used by running this service with Kafka and
Postgres, so the easy option for another team was to copy the code, and copies drift apart.

## Decision
Package the domain project as `FraudEngine.Rules`.

- One entry point: `RuleSet.Create(version, settings)`, then `Evaluate(transaction, history)`.
- Scoring and severity live in the package, so every user reaches the same decision. The worker uses the same call.
- Users can add their own rules. Codes must be unique and scores must be 1 to 100.
- No dependencies. The individual rules are internal, and a test lists every public type.
- Semantic versioning. A change to default limits or scoring is a major version, because it changes decisions.

## Alternatives rejected
- **An HTTP API that evaluates a transaction.** Suits teams that do not use .NET and applies rule changes at once, but
  adds a network call and makes the caller depend on this service being up.
- **Copying the code, or a Git submodule.** No versions, and fixes do not arrive on their own.
- **Separate packages per rule.** Nobody has asked to pick and choose, and it multiplies what has to be versioned.

## Consequences
- Each user must upgrade to get a fix or a new rule, so different teams can run different versions.
- Limits are not shared: each user supplies their own settings.
- The public types are now a promise. Changing them means a new major version.
- The package is built by CI but not published to a feed. Before publishing it privately, consumers should map the
  `FraudEngine.*` name to that feed, so a package of the same name elsewhere cannot be installed by mistake.
- The assembly and namespaces are still called `FraudEngine.Domain`; only the package has the new name.
