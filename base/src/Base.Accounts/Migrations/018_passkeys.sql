-- Passkeys (AUTH-17): a way to sign in and to confirm a step beside the password with the authenticator code. A passkey is a key pair on the person's device; the private half
-- never leaves it, the app keeps the public half. Only what the check needs is stored: no attestation, no biometric data, no user handle (it is derived from users.id, 16 bytes
-- that carry no name).
--   passkeys            one row per passkey of a person (users.id, on delete cascade like every table of a person, AUTH-12). The credential id is unique across ALL people.
--                       sign_count is the counter of the authenticator (0 for a synced passkey); aaguid is the kind of authenticator, kept to recognise it; backup_eligible and
--                       backed_up say whether the passkey may be and is synced to other devices.
--   passkey_challenges  the open challenges: only the SHA-256 of the 32 bytes, never the challenge itself. A challenge lives 5 minutes and is deleted when it is looked up
--                       (delete ... returning), so it works at most once. user_id and session_id bind a registration and a confirmation to the session that asked for it; ip (a
--                       sign-in only, before there is a session) limits the open ones per address.
--   sessions.strength   how a session began: 'password' (password and code, a recovery code, the hub, the setup) or 'passkey'. Removing a passkey ends the other 'passkey' sessions.
-- Nothing that exists is rewritten: every session so far is 'password'.
create table passkeys (
  id              uuid primary key default gen_random_uuid(),
  user_id         uuid not null references users (id) on delete cascade,
  credential_id   bytea not null unique check (octet_length(credential_id) between 16 and 1023),
  public_key      bytea not null,
  sign_count      bigint not null default 0 check (sign_count >= 0),
  name            text not null check (char_length(name) between 1 and 60),
  aaguid          uuid,
  backup_eligible boolean not null default false,
  backed_up       boolean not null default false,
  created_at      timestamptz not null default now(),
  last_used_at    timestamptz
);
create index passkeys_user_idx on passkeys (user_id, created_at);

create table passkey_challenges (
  hash        bytea primary key,
  purpose     text not null check (purpose in ('register', 'login', 'confirm')),
  user_id     uuid references users (id) on delete cascade,
  session_id  uuid,
  ip          text,
  expires_at  timestamptz not null
);
create index passkey_challenges_expires_idx on passkey_challenges (expires_at);

alter table sessions add column strength text not null default 'password' check (strength in ('password', 'passkey'));
