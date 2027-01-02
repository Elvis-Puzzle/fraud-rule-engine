# FraudEngine.Rules

Judges one transaction against an account's recent history and returns a score, a severity and the reasons.
No database, message broker or web server is needed, and the package has no dependencies.

```csharp
var rules = RuleSet.Create(version: 1, new FraudRuleOptions { BlacklistedMerchantCategoryCodes = ["7995"] });

FraudAssessment result = rules.Evaluate(transaction, history);
// result.IsFlagged, result.Score, result.Severity, result.TriggeredRules
```

- `history` is the account's earlier transactions, going back at least `Settings.HistoryLookbackMinutes`.
- Amount limits are in `BaseCurrency`. Give a rate in `CurrencyRates` for every other currency you accept.
- Add your own rules by implementing `IFraudRule`:

```csharp
var rules = RuleSet.Create(1, settings, currency => [new MyRule(currency)]);
```

## Versions

The version number follows semantic versioning. A major change can break your code, a minor one adds to it,
and a patch fixes behaviour. A change to default limits or scoring is treated as major, because it changes decisions.
