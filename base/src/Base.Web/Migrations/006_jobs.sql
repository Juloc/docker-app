-- The durable job queue (decision 739): work an app wants done later, in the background, once, and again after a crash or a restart (an import, the derivatives of a picture, a nightly job).
-- The app's code puts a job here IN ITS OWN TRANSACTION (Jobs.QueueAsync), so a job exists exactly when the write that caused it exists; one worker per process (JobWorker) takes due jobs with
-- FOR UPDATE SKIP LOCKED and runs the handler of the job's kind. Nothing here is a secret, but the payload is the app's: done jobs are deleted after a week, failed ones after a month.
--   key         names the work inside its kind (a file id, a day): one row per (kind, key), so the work is queued once; a finished or failed one is queued again by the next call
--   state       waiting (due at run_after), running (taken, leased_until says until when), done, or failed (out of tries)
--   tries       how many runs were started so far; a run that never finished (the lease ran out) counts
--   run_after   the earliest start; a failed run moves it by the back-off
--   last_error  the type and the beginning of the message of the last failure, for the person who looks
create table jobs (
  id            bigint generated always as identity primary key,
  kind          text not null check (char_length(kind) between 1 and 60),
  key           text not null check (char_length(key) between 1 and 200),
  payload       jsonb not null default '{}',
  state         text not null default 'waiting' check (state in ('waiting', 'running', 'done', 'failed')),
  tries         int not null default 0,
  run_after     timestamptz not null,
  leased_until  timestamptz,
  last_error    text check (char_length(last_error) <= 400),
  created_at    timestamptz not null,
  updated_at    timestamptz not null,
  unique (kind, key)
);
create index jobs_due on jobs (run_after, id) where state in ('waiting', 'running');
create index jobs_finished on jobs (updated_at) where state in ('done', 'failed');
