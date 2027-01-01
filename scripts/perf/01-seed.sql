-- Synthetic data for index experiments. Throwaway databases only.
-- 2,000,000 rows spread evenly over 20,000 accounts + 200,000 rows on one "hot" account, over 90 days.
SELECT setseed(0.42);
INSERT INTO fraud_rule_engine.transaction_snapshots
  (id, transaction_id, account_id, customer_id, amount, currency, category, channel,
   is_new_payee, country_code, occurred_at, created_at)
SELECT gen_random_uuid(), 'tx-' || g,
       CASE WHEN g <= 2000000 THEN 'acc-' || (g % 20000) ELSE 'acc-hot' END,
       'cust-' || (g % 15000), round((random() * 5000)::numeric, 2), 'ZAR', 'groceries', 0,
       false, 'ZA', now() - random() * interval '90 days', now()
FROM generate_series(1, 2200000) AS g;
VACUUM ANALYZE fraud_rule_engine.transaction_snapshots;
