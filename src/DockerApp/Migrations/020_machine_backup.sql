-- docker app, decision 188: the backup of the whole machine. A target is a row with a kind (only "folder" exists in this slice; the SFTP kinds come with the next one). A run is one backup set; a test is one test restore.
-- The keys are in `connection_keys` (sealed, as Caddy's key is): the machine backup key, the backup key wrapped by the recovery key, and the recovery key itself only until the owner said "I saved it".
alter table connection_keys drop constraint connection_keys_name_check;
alter table connection_keys add constraint connection_keys_name_check check (name in ('caddy', 'machine-backup', 'machine-backup-wrapped', 'machine-backup-recovery'));

create table backup_targets (
  id         uuid primary key,
  kind       text not null check (kind in ('folder')),
  name       text not null check (length(name) between 1 and 60),
  path       text not null check (length(path) between 1 and 500),
  enabled    boolean not null default true,
  created_at timestamptz not null default now()
);

create table backup_runs (
  id          uuid primary key,
  set_name    text not null check (length(set_name) between 1 and 60),
  kind        text not null check (kind in ('daily', 'manual')),
  started_at  timestamptz not null,
  finished_at timestamptz,
  state       text not null check (state in ('running', 'ok', 'failed')),
  step        text check (step is null or length(step) <= 40),                -- the step a failure stopped at
  error       text check (error is null or length(error) <= 200),             -- a fixed code, never a text of Docker or a path
  size_bytes  bigint not null default 0 check (size_bytes >= 0),
  files       int not null default 0 check (files >= 0),
  targets_ok  int not null default 0 check (targets_ok >= 0),
  targets_bad int not null default 0 check (targets_bad >= 0),
  job_run     bigint
);
create index backup_runs_started on backup_runs (started_at desc);

create table backup_tests (
  id       uuid primary key,
  run_at   timestamptz not null,
  set_name text not null check (length(set_name) between 0 and 60),
  stack    text check (stack is null or length(stack) <= 63),
  state    text not null check (state in ('ok', 'failed', 'none')),
  detail   text not null default '' check (length(detail) <= 400)
);
create index backup_tests_run on backup_tests (run_at desc);

-- small facts: the stack the test restore took last (round robin), when the recovery key was made
create table backup_state (
  key   text primary key check (length(key) <= 40),
  value text not null check (length(value) <= 200)
);
