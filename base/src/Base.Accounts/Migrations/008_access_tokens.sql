-- Access tokens (1.3, TOOL-02, SEC-07): the way in of the tool door, one per person and purpose. A token belongs to exactly ONE person and acts as that person with that person's role.
--   hash          the SHA-256 of the token (256 random bits, like a session); the token itself is shown once when it is made and is never stored, so this table cannot be used to get in
--   read_only     a token that never writes (the tool door refuses it a write, the next slice)
--   created_by    the administrator who made it (the person itself, or another person: the history says which); kept as null when that person is deleted
--   expires_at    required, at most 365 days after it was made
--   last_used_at  at most once a minute
--   revoked_at    a revoked token stays in the list as revoked
-- The token of a person who is deleted goes with them (on delete cascade); a blocked person's token is refused while they are blocked.
create table access_tokens (
  id            uuid primary key,
  user_id       uuid not null references users (id) on delete cascade,
  name          text not null,
  hash          text not null,
  read_only     boolean not null default false,
  created_at    timestamptz not null,
  created_by    uuid references users (id) on delete set null,
  expires_at    timestamptz not null,
  last_used_at  timestamptz,
  revoked_at    timestamptz,
  check (expires_at <= created_at + interval '365 days')
);
create unique index access_tokens_hash on access_tokens (hash);
create index access_tokens_user on access_tokens (user_id);
