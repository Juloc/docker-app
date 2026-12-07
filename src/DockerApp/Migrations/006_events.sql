-- docker app V1, slice 7 (docs/V1-BUILD.md, "Slice 7"): Docker events and messages.
-- An event of Docker (a crash, an out-of-memory kill, a failing health check, a restart loop) is a line of the history written by "docker" (action event.<kind>). The same container and kind within the
-- repeat window is ONE line that counts (times) and moves to the newest moment, so a loop does not fill the page. "Needs a look" lists the lines nobody has marked as seen.
alter table history add column times int not null default 1 check (times >= 1);
alter table history add column seen_at timestamptz;
alter table history add column seen_by text check (seen_by is null or length(seen_by) <= 64);
create index history_open_events on history (at desc) where who_kind = 'docker' and seen_at is null;

-- The messages that are to reach the owner through JulOS (decision 75). Nothing sends them yet: the base has no client for JulOS's "notify" door, so they wait here (at most 100, at most 24 hours, the
-- shape of the base's outbox in docs/CONTRACT.md) behind one seam, IMessageSender. A row names what happened by a code and where to look, never a text of Docker, a log line or a setting.
-- The rows are the machine's, not a person's: the permission of the service is the owner check (DATA-03).
create table outbox (
  id         bigint generated always as identity primary key,
  at         timestamptz not null default now(),
  what       text not null check (length(what) between 1 and 60),        -- event.crash, event.oom, event.unhealthy, event.restart_loop
  subject    text not null check (length(subject) between 1 and 200),    -- the container
  stack      text check (stack is null or length(stack) <= 63),
  severity   text not null check (severity in ('danger', 'warn')),
  link       text not null check (length(link) between 1 and 300 and left(link, 1) = '/'),   -- a path of this app, as the contract wants it (relative)
  history_id bigint,
  sent_at    timestamptz,
  attempts   int not null default 0
);
create index outbox_waiting on outbox (id) where sent_at is null;
