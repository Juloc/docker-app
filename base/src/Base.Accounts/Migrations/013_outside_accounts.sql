-- Outside accounts (decision 367, OAuth 2 with PKCE S256): a person connects an account at another service (the first provider is Google) so the app may work for them there.
-- Every secret is stored sealed with the SecretBox (AES-256-GCM, the key is not in the database), bound to the person's id (the client secret to its provider), so a value copied to another row does not open.
--   outside_clients       the installation's OAuth client per provider: the id and the sealed secret, entered by an administrator.
--   outside_flows         a connect under way: the state only as a hash, the PKCE verifier and the code sealed, the hash of the session that began it (only that session may finish it); used once, ten minutes.
--   outside_accounts      the connection of a person: ONE outside account per person per provider (the primary key) and ONE person per account (the unique label per provider); the tokens sealed; the scopes granted;
--                         the state is "connected" or "needs_reconnect" (the refresh token is dead, the person connects again); rejected_at remembers a 401 of the access token (a second one in a short time ends the connection);
--                         generation is a number from the sequence outside_generation, new at every connect (the insert and the update of a reconnect both take the next one; never counted per row, so a row that was deleted and made again never repeats
--                         one): a refresh that began under one connect can never overwrite or flip the next one, not even after a disconnect and a connect (it is conditional on the generation it read).
--   outside_revoke_queue  every token that must die at the provider goes in here FIRST (a disconnect, another account, a refused grant, a deleted person by trigger) and leaves it only when the provider answered 2xx or 400.
--                         account_label is the account the token belonged to: a late revoke is dropped when a live connection of the same account exists (a provider revokes by GRANT and would end the new grant too).
--                         purpose says what the sealed token is ('refresh' or 'access' as copied from an account, 'revoke' as queued by the server); it is part of what the SecretBox binds the value to.
create sequence outside_generation;

create table outside_clients (
  provider       text primary key check (provider ~ '^[a-z][a-z0-9-]{0,39}$'),
  client_id      text not null check (length(client_id) between 1 and 200),
  secret_sealed  text not null,
  updated_at     timestamptz not null default now()
);

create table outside_flows (
  state_hash       text primary key,
  provider         text not null,
  user_id          uuid not null references users (id) on delete cascade,
  session_hash     text not null,
  verifier_sealed  text not null,
  redirect_uri     text not null,
  code_sealed      text,
  created_at       timestamptz not null default now(),
  expires_at       timestamptz not null
);
create index outside_flows_user on outside_flows (user_id, provider);

create table outside_accounts (
  user_id            uuid not null references users (id) on delete cascade,
  provider           text not null,
  account_label      text not null check (length(account_label) between 1 and 300),
  refresh_sealed     text,
  access_sealed      text,
  access_expires_at  timestamptz,
  scopes             text not null default '',
  state              text not null default 'connected' check (state in ('connected', 'needs_reconnect')),
  state_reason       text,
  connected_at       timestamptz not null default now(),
  rejected_at        timestamptz,
  generation         bigint not null default nextval('outside_generation'),
  primary key (user_id, provider)
);
create unique index outside_accounts_label on outside_accounts (provider, lower(account_label));

create table outside_revoke_queue (
  id            bigserial primary key,
  user_id       uuid not null,
  provider      text not null,
  token_sealed  text not null,
  account_label text,
  purpose       text not null default 'revoke' check (purpose in ('refresh', 'access', 'revoke')),
  attempts      int not null default 0,
  next_at       timestamptz not null default now(),
  created_at    timestamptz not null default now()
);
create index outside_revoke_due on outside_revoke_queue (next_at);

-- The token of a person who is deleted goes into the queue BY TRIGGER (no foreign key, so the row outlives the person); UserStore.DeleteAsync stays as it is.
create function outside_person_deleted() returns trigger language plpgsql as $$
begin
  insert into outside_revoke_queue (user_id, provider, token_sealed, purpose, account_label)
  select user_id, provider, coalesce(refresh_sealed, access_sealed), case when refresh_sealed is not null then 'refresh' else 'access' end, account_label
    from outside_accounts where user_id = old.id and coalesce(refresh_sealed, access_sealed) is not null;
  return old;
end $$;
create trigger outside_person_before_delete before delete on users for each row execute function outside_person_deleted();
