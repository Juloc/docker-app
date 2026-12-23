-- Several accounts of one provider for one person (decision 912, opt-in by OutsideProvider.MaxAccounts).
--   outside_accounts.id          every connection has a number of its own, the key from now on; it stays through every new connect of the same account and ends with the disconnect. Rows that exist get one here.
--   outside_accounts.is_default  the account that every statement without a number means; at most one per person and provider (the partial unique index). Rows that exist are the only one of their person and provider, so they are it.
--                                The column default is true so a plain insert still means "the account of this person" as before.
--   one person per account stays: the unique label per provider of migration 013. The sealed tokens stay bound to kind, provider and person, so no row has to be sealed again.
--   outside_flows.kind           what the start asked for: null = the way of before, 'add' = one more account, 'reconnect' = exactly the account of account_id again.
--   outside_flows.scopes         what was asked in THIS flow; the finish compares the grant with it.
-- The queue of tokens to revoke and the trigger of a deleted person already work row by row and stay as they are.
alter table outside_accounts add column id uuid not null default gen_random_uuid();
alter table outside_accounts drop constraint outside_accounts_pkey;
alter table outside_accounts add primary key (id);
alter table outside_accounts add column is_default boolean not null default true;
create unique index outside_accounts_default on outside_accounts (user_id, provider) where is_default;
create index outside_accounts_person on outside_accounts (user_id, provider);

alter table outside_flows add column kind text check (kind in ('add', 'reconnect')), add column account_id uuid, add column scopes text;
alter table outside_flows add constraint outside_flows_account check (coalesce(kind = 'reconnect', false) = (account_id is not null));
