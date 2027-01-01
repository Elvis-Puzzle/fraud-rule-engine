# 5. One base currency; unknown currencies raise a case

**Status:** accepted

## Context
Limits such as "more than 50,000" only mean something in one currency. Comparing raw numbers treats 60,000 yen as more
than 10,000 dollars.

## Decision
Write every limit in one base currency (ZAR by default) and convert amounts before comparing, using rates from
configuration. A currency without a rate raises an `UNSUPPORTED_CURRENCY` case for a person to review.

## Alternatives rejected
- **A limit per currency.** Multiplies every setting, and amounts in different currencies still cannot be added up.
- **A live rate service per transaction.** Adds a network call and a new way to fail, for precision that "is this
  large?" does not need.
- **Ignore unknown currencies.** Fraud in that currency would pass silently.
- **Dead-letter unknown currencies.** The rules that do not use amounts would never run.

## Consequences
- Rates drift until someone updates them. They must never be used for accounting.
- `ICurrencyConverter` is the single place to add a live source later.
- A new currency creates extra cases until its rate is configured. That is noisy, but safe.
