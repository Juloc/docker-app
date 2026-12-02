-- Connect (the granting half, CONTRACT-03): another app asks this app for a key by the connect protocol, and this app is the GRANTER.
--   connected_apps  one row per origin (scheme, host in punycode, port) of an asking app: the name it gave, the return address of the last connect (a different path needs the person's tick), the scopes granted,
--                   the SHA-256 of its key (never the key; null once the key is revoked) and when it was revoked. Connecting the same origin again replaces the key (the old one stops).
--   connect_codes   the one-time code of the exchange: only its hash, 60 seconds, once, bound to the challenge (PKCE S256), the return address and the person who allowed it. The key is made only when the code is
--                   redeemed; the row then keeps the app and the hash of that key, so a replayed code (with proof) can revoke exactly what it created. Rows stay 10 minutes after the code runs out, to recognise a replay.
create table connected_apps (
  id          uuid primary key,
  origin      text not null,
  name        text not null,
  return_uri  text not null,
  scopes      text[] not null,
  key_hash    text,
  granted_by  uuid references users (id) on delete set null,
  linked_at   timestamptz not null,
  revoked_at  timestamptz
);
create unique index connected_apps_origin on connected_apps (lower(origin));
create unique index connected_apps_key on connected_apps (key_hash) where key_hash is not null;

create table connect_codes (
  hash        text primary key,
  origin      text not null,
  name        text not null,
  return_uri  text not null,
  challenge   text not null,
  scopes      text[] not null,
  user_id     uuid not null references users (id) on delete cascade,
  base_url    text not null,
  created_at  timestamptz not null,
  expires_at  timestamptz not null,
  used        boolean not null default false,
  used_at     timestamptz,
  app_id      uuid references connected_apps (id) on delete cascade,
  key_hash    text
);
create index connect_codes_origin on connect_codes (lower(origin));
