# 9. Versioned rule settings in the database

**Status:** accepted

## Context
Limits and the merchant blacklist were in a settings file. Changing one meant a deployment, although it is a business
decision, and nothing recorded who changed a limit or which limits had raised a case. Blacklisted merchants can change
daily, by the thousands.

## Decision
- Settings are saved in Postgres as numbered versions with who, when and why. A change adds a version and never edits an
  old one. Undo saves an older version again as a new one.
- Every fraud case records the version that raised it.
- A change names the version it was based on. If someone else saved first, it is refused. The version number is the
  primary key, so this holds even when two people save at the same moment.
- The worker checks for changes every 30 seconds and replaces the whole rule set at once, so one transaction is always
  judged by one version.
- The blacklist has its own table. Removed entries stay, with who removed them and when.
- Only the `FraudRiskManager` role may change either. Analysts, who work on cases, cannot switch off a rule.

## Alternatives rejected
- **Keep the file.** Every change is a deployment, and there is no history next to the cases.
- **One database column per setting.** Every new rule would need a schema change. JSON avoids that, and the settings are
  still checked in code before saving and after loading.
- **Put the blacklist in the versioned settings.** Each new merchant would copy the whole list into a new version.
- **Notify workers immediately (Postgres `LISTEN/NOTIFY` or a Kafka topic).** Faster, but a missed message leaves a worker
  on old settings unnoticed. Checking regularly corrects itself, and 30 seconds is fast enough.
- **A configuration service or feature-flag product.** Another system to run, and the history would be away from the cases.

## Consequences
- For up to 30 seconds, two workers can use different settings. The version on each case shows which one applied.
- A worker refuses to start without valid settings. If a later check fails, it keeps the last good ones and logs an error.
- Blacklist changes do not create a settings version. The case records the merchant and code that matched, and the
  table shows when each entry was added and removed.
- One person can change a limit alone. Requiring a second person to approve is a possible next step.
- The `RuleSettings:Initial` section is only used for an empty database. Changing it later has no effect.
