-- Remember this device for 30 days (AUTH-18, decision 419): a person who ticked the box on the code page of the sign-in gets a device token (256 random bits) in a long-lived cookie
-- limited to /sign-in. With a right password and a valid token of THAT person the next sign-in makes its session without asking the code again.
--   remembered_devices  id          the handle of the row for the list on /account and its buttons (the hash is never shown or sent)
--                       hash        the SHA-256 of the token in the cookie (never the token itself, so the table cannot be used to sign in)
--                       user_id     the person (users.id, on delete cascade like every table of a person, AUTH-12)
--                       label       a short name of the device from its user agent ("Firefox on Linux"), cleaned and cut; for people to read, never trusted
--                       created_at  when it was remembered; expires_at is 30 days after it and is NOT moved by use
--                       last_used   when it last skipped the code
-- A session that began this way says so: sessions.strength may now also be 'password+device' (password right, the code skipped because of the device).
create table remembered_devices (
  id          uuid primary key,
  hash        bytea not null unique,
  user_id     uuid not null references users (id) on delete cascade,
  label       text not null default '',
  created_at  timestamptz not null,
  last_used   timestamptz,
  expires_at  timestamptz not null
);
create index remembered_devices_user_idx on remembered_devices (user_id, created_at);
create index remembered_devices_expires_idx on remembered_devices (expires_at);

alter table sessions drop constraint sessions_strength_check;
alter table sessions add constraint sessions_strength_check check (strength in ('password', 'passkey', 'password+device'));
