-- docker app V1, slice 9 (docs/V1-BUILD.md, "Slice 9"): the terminal of a container and its recording (decision 77).
-- A session is one row from the moment it opens; its frames are what the screen showed. Output is kept as bytes (the escape sequences too, so a recording can be shown again); INPUT is kept as its size only: what a person types
-- at a prompt that does not echo (a password) must not be stored, and what is echoed is already in the output. The rows are the machine's, not a person's: the permission of the service is the owner check (DATA-03).
create table terminal_sessions (
  id           uuid primary key,
  container    text not null check (length(container) between 1 and 128),
  stack        text check (stack is null or length(stack) <= 63),
  who_kind     text not null check (who_kind in ('person', 'ai')),
  who_id       text not null default '' check (length(who_id) <= 64),
  chat         text check (chat is null or length(chat) <= 200),
  started_at   timestamptz not null,
  ended_at     timestamptz,
  end_reason   text check (end_reason is null or end_reason in ('closed', 'ended', 'idle', 'too_long', 'shutdown', 'lost')),
  exit_code    int,
  input_bytes  bigint not null default 0,
  output_bytes bigint not null default 0,
  truncated    boolean not null default false,        -- the cap of the recording was reached: the rest of the output is not kept
  expires_at   timestamptz not null                   -- kept until then (the setting terminal.keepDays after the end, 7 days by default as the copies are)
);
create index terminal_sessions_expiry on terminal_sessions (expires_at);

create table terminal_frames (
  session_id uuid not null references terminal_sessions (id) on delete cascade,
  seq        int not null,
  at         timestamptz not null,
  dir        text not null check (dir in ('i', 'o')),
  bytes      int not null check (bytes >= 0),
  data       bytea,                                    -- null for an input frame: only its size is kept
  primary key (session_id, seq)
);

-- the history's lines of a terminal (terminal.open, terminal.close) name the recording
alter table history add column terminal_id uuid;
