-- docker app V1, slice 5 (docs/V1-BUILD.md, "Slice 5"): the keys this app holds for the other apps it calls. Today one: the key of Caddy's "Installation" connection
-- (Bearer cdy_..., decision 73). The key is sealed with the base's SecretBox, bound to the id of its row, and never shown again: the settings page only says that one is set.
create table connection_keys (
  name       text primary key check (name in ('caddy')),
  id         uuid not null,                                   -- the row the sealed key is bound to (SecretBox)
  sealed     bytea not null,
  updated_at timestamptz not null default now()
);
