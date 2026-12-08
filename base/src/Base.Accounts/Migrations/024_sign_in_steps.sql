-- The second step of the sign-in (AUTH-06, AUTH-08, decision 417): the password is checked first, and only a person with a right password gets a pending step in which the code is asked.
-- No session exists until the code is right. The password is never kept: the row holds only who, from which address and how often a code was tried.
--   sign_in_steps  hash        the SHA-256 of the 256 random bits in the person's cookie (never the token itself, so the table cannot be used to go on)
--                  user_id     the person whose password was right (users.id, on delete cascade like every table of a person, AUTH-12)
--                  ip          the address that gave the password: the second step is taken from the same address only
--                  tries       how many codes were tried; at most 5, then the step is gone and the person begins again
--                  expires_at  five minutes after the password; the row is deleted when it is used (delete ... returning), so it works once, and when it ran out
create table sign_in_steps (
  hash        bytea primary key,
  user_id     uuid not null references users (id) on delete cascade,
  ip          text not null,
  tries       integer not null default 0 check (tries >= 0),
  expires_at  timestamptz not null
);
create index sign_in_steps_user_idx on sign_in_steps (user_id);
create index sign_in_steps_expires_idx on sign_in_steps (expires_at);
