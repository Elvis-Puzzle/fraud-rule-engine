-- Same query as FraudCaseRepository.GetRecentHistoryAsync, under five index setups.
\set QUIET on
SET search_path = fraud_rule_engine;
DROP INDEX ix_transaction_snapshots_account_id_occurred_at;
CREATE OR REPLACE PROCEDURE pg_temp.noop() LANGUAGE sql AS '';
\set q 'EXPLAIN (ANALYZE, BUFFERS) SELECT * FROM transaction_snapshots WHERE account_id = :''acc'' AND occurred_at >= now() - interval ''24 hours'' ORDER BY occurred_at DESC;'

\echo '=================== A: no index'
\set acc 'acc-123'
:q
:q
\echo '--- hot account'
\set acc 'acc-hot'
:q

\echo '=================== B: (account_id) only'
CREATE INDEX ix_exp ON transaction_snapshots (account_id); ANALYZE transaction_snapshots;
\set acc 'acc-123'
:q
:q
\echo '--- hot account'
\set acc 'acc-hot'
:q
DROP INDEX ix_exp;

\echo '=================== C: (occurred_at) only'
CREATE INDEX ix_exp ON transaction_snapshots (occurred_at); ANALYZE transaction_snapshots;
\set acc 'acc-123'
:q
:q
\echo '--- hot account'
\set acc 'acc-hot'
:q
DROP INDEX ix_exp;

\echo '=================== D: (occurred_at, account_id) - wrong column order'
CREATE INDEX ix_exp ON transaction_snapshots (occurred_at, account_id); ANALYZE transaction_snapshots;
\set acc 'acc-123'
:q
:q
\echo '--- hot account'
\set acc 'acc-hot'
:q
DROP INDEX ix_exp;

\echo '=================== E: (account_id, occurred_at) - current schema'
CREATE INDEX ix_transaction_snapshots_account_id_occurred_at ON transaction_snapshots (account_id, occurred_at);
ANALYZE transaction_snapshots;
\set acc 'acc-123'
:q
:q
\echo '--- hot account'
\set acc 'acc-hot'
:q
\echo '--- index sizes'
SELECT indexrelname, pg_size_pretty(pg_relation_size(indexrelid)) FROM pg_stat_user_indexes WHERE relname = 'transaction_snapshots';
