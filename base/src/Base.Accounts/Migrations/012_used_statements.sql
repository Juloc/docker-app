-- Used statements (tool door, 1.3, SEC-07, TOOL-03, decision 352): the hub's signed statement for a tool call is used ONCE. The app remembers the jti of a statement in memory until the statement can no longer pass, which a restart forgets;
-- for a WRITE the jti is also stored here, inside the write's own transaction (it commits or rolls back with the change), so a statement shown again after a restart, or an HTTP retry that the restart cut, is refused as a replay and never writes twice.
--   jti         the statement's own id (128 bits or more, from the hub's signer)
--   expires_at  when the statement can no longer pass (its exp plus the skew); older rows are deleted by the statement that inserts the next one
create table used_statements (
  jti         text primary key,
  expires_at  timestamptz not null
);
