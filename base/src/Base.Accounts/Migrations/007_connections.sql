-- Connect, the ASKING half (CONTRACT-03): this app asks the hub or another app of the family for a key.
--   connect_asks      a connect that was started and not yet answered: only the hash of the state, the verifier sealed with the key that is not in the database, the session and the person it belongs to, the granter's
--                     origin, what was asked, the return address that was sent. Ten minutes, used once (the row is deleted when the way back takes it), gone with the session.
--   app_connections   one row per granter origin: what this app is connected to. The key of another app is sealed (SecretBox, bound to the origin); the key of the hub lives with the hub's settings (hub.app_key) and
--                     this row only remembers what the connect set and how to recognise it (the SHA-256 of the hub key, the sign-in client's issuer and id, the AI address and the SHA-256 of its key), so unlinking takes back exactly what it made and nothing the administrator typed by hand since.
create table connect_asks (
  id            uuid primary key,
  state_hash    text not null,
  user_id       uuid not null references users (id) on delete cascade,
  session_id    uuid not null references sessions (id) on delete cascade,
  granter       text not null,
  kind          text not null check (kind in ('hub', 'app')),
  want          text[] not null,
  return_uri    text not null,
  verifier_sealed text not null,
  created_at    timestamptz not null,
  expires_at    timestamptz not null
);
create unique index connect_asks_state on connect_asks (state_hash);
create index connect_asks_user on connect_asks (user_id);

create table app_connections (
  id             uuid primary key,
  origin         text not null,
  kind           text not null check (kind in ('hub', 'app')),
  name           text not null,
  base_url       text not null,
  key_sealed     text,
  scopes         text[] not null,
  app_id         text,
  signin_issuer  text,
  signin_client_id text,
  ai_base        text,
  key_hash       text,
  ai_key_hash    text,
  linked_by      uuid references users (id) on delete set null,
  linked_at      timestamptz not null
);
create unique index app_connections_origin on app_connections (lower(origin));
