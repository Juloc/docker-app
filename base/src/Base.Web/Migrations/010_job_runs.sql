-- A job with steps that survives a restart (decision 785): what an app shows as an update with a bar, a gap ("restarts, about 20 s") and a result, and what another app (the hub) can follow. Not the queue of 006_jobs.sql (that one runs
-- work later; this one REPORTS work that is running): the app's code starts a run (JobRuns.StartAsync), reports steps, part-progress and gaps, and ends it; everything is in these two tables, so a page that comes back after a restart reads where the run is.
--   steps         the steps the run was started with, [{"key":"pull","weight":3}, ...]; the bar is the weighted share of the steps (a running step counts by its part-progress)
--   state         running, ok, failed or cancelled; outcome is the code of the end (ok, or a short code of the reason, which the panel shows as the text err.<code>)
--   last_seq      the seq of the newest event of this run (events are numbered 1, 2, 3 ... per run)
--   change        a global counter that moves with every event of any run: the cursor of the list of runs. A trigger gives it, after a lock that lasts until the commit, so the numbers are
--                 handed out in the order the writes COMMIT: a reader that has seen change N never misses a smaller one that is still in flight (no gap in the cursor, nothing to dedupe).
-- The events are append only; the kinds are step (a step starts or ends), progress (done of total of a step), gap (the app says it is away for a moment, with the seconds) and end.
create sequence job_run_change;

create table job_runs (
  id           bigint generated always as identity primary key,
  kind         text not null check (char_length(kind) between 1 and 60),
  title        text not null check (char_length(title) between 1 and 200),
  subject      text check (char_length(subject) <= 200),
  actor        text check (char_length(actor) <= 100),
  steps        jsonb not null default '[]',
  state        text not null default 'running' check (state in ('running', 'ok', 'failed', 'cancelled')),
  outcome      text check (char_length(outcome) <= 60),
  last_seq     int not null default 0,
  change       bigint not null default 0,
  created_at   timestamptz not null,
  finished_at  timestamptz
);
create index job_runs_change on job_runs (change);

create function job_runs_change() returns trigger language plpgsql as $$
begin
  perform pg_advisory_xact_lock(785);            -- released at the commit: the next writer gets its number only after this one is visible
  new.change := nextval('job_run_change');
  return new;
end $$;
create trigger job_runs_change before insert or update on job_runs for each row execute function job_runs_change();
create index job_runs_running on job_runs (id) where state = 'running';

create table job_run_events (
  job_id       bigint not null references job_runs (id) on delete cascade,
  seq          int not null,
  at           timestamptz not null,
  kind         text not null check (kind in ('step', 'progress', 'gap', 'end')),
  step         text check (char_length(step) <= 60),
  step_state   text check (step_state in ('running', 'done', 'failed', 'skipped')),
  done         bigint,
  total        bigint,
  unit         text check (char_length(unit) <= 20),
  gap_what     text check (char_length(gap_what) <= 80),
  gap_seconds  int,
  outcome      text check (char_length(outcome) <= 60),
  primary key (job_id, seq)
);
