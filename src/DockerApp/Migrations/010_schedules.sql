-- docker app, decision 91: schedules (Zeitplaene). A task the program does by itself at a fixed time, and the last runs of each.
-- The rows are the machine's, not a person's (the same as the history and the update marks): the permission of the service is the owner check (DATA-03).

-- a run of a schedule writes history lines by "schedule" (the line says "Zeitplan <name>")
alter table history drop constraint if exists history_who_kind_check;
alter table history add constraint history_who_kind_check check (who_kind in ('person', 'ai', 'window', 'docker', 'schedule'));

-- an update that a schedule rolls out is a version too, made by the schedule
alter table stack_versions drop constraint if exists stack_versions_author_kind_check;
alter table stack_versions add constraint stack_versions_author_kind_check check (author_kind in ('person', 'ai', 'window', 'adopt', 'schedule'));

create table schedules (
  id          uuid primary key,
  name        text not null check (length(name) between 1 and 50),
  kind        text not null check (kind in ('cleanup_images', 'check_updates', 'restart_stack', 'restart_container', 'update_stack')),
  target      text check (target is null or length(target) between 1 and 63),     -- the stack or the container of the kinds that need one
  freq        text not null check (freq in ('daily', 'weekly', 'monthly')),
  weekday     int check (weekday is null or weekday between 0 and 6),             -- 0 is Sunday (System.DayOfWeek), weekly only
  month_day   int check (month_day is null or month_day between 1 and 31),        -- monthly only; a shorter month runs on its last day
  hour        int not null check (hour between 0 and 23),
  minute      int not null check (minute between 0 and 59),
  paused      boolean not null default false,
  created_at  timestamptz not null default now(),
  created_by  text not null check (length(created_by) between 1 and 64),
  next_run_at timestamptz,                                                       -- null while paused
  next_zone   text check (next_zone is null or length(next_zone) <= 64),          -- the zone next_run_at was worked out in: another zone asks for it again
  check ((freq = 'weekly') = (weekday is not null)),
  check ((freq = 'monthly') = (month_day is not null)),
  check ((kind in ('restart_stack', 'restart_container', 'update_stack')) = (target is not null))
);
create unique index schedules_name on schedules (name);
create index schedules_due on schedules (next_run_at) where not paused;

-- the last 50 runs of each schedule (the store trims after each run)
create table schedule_runs (
  id          bigint generated always as identity primary key,
  schedule_id uuid not null references schedules (id) on delete cascade,
  started_at  timestamptz not null,
  finished_at timestamptz,
  result      text not null default 'running' check (length(result) <= 100),     -- 'running', 'ok' or the fixed word it failed with
  by_hand     boolean not null default false,                                    -- started by a person ("run now") or an AI, not by the clock
  freed       bigint check (freed is null or freed >= 0),                        -- the bytes a clean-up gave back
  history_id  bigint                                                             -- the line of the history of the work itself, when there is one (no key: the line may be cleaned away)
);
create index schedule_runs_of on schedule_runs (schedule_id, id desc);
