-- An app in a cross-site frame of a desk gets its own session by a hand-over (decision 759, AUTH-02): the person signs in through the hub in a window the frame opens, that window makes a ONE-TIME code, and the frame trades it for a NEW session of the same person.
--   frame_handovers  hash        the SHA-256 of the code (256 random bits, only in the window's page and in the message to the frame; never stored itself, so the table cannot be used to sign in)
--                    user_id     the person whose session made the code (the new session is for that person only)
--                    hub_sid     the hub's session of the window's sign-in, so the hub's back-channel logout ends the framed session too
--                    expires_at  sixty seconds after it was made; the code works once (the row is deleted by the trade, used or not)
--   sessions.framed  the session was made by a hand-over (shown in the person's devices, ended like any other)
create table frame_handovers (
  hash        text primary key,
  user_id     uuid not null references users (id) on delete cascade,
  hub_sid     text,
  expires_at  timestamptz not null
);
create index frame_handovers_expires_idx on frame_handovers (expires_at);

alter table sessions add column framed boolean not null default false;
