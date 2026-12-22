-- docker app, decision 203: what a set holds, kept with the run, so the page that offers "put back" can list the apps of a set (their size, their database and volumes) without opening the target (a sleeping NAS is never woken for a look).
-- A JSON list: [{"k": "db_own|db_shared|db_globals|volume|stacks", "s": "stack or null", "p": "part (volume, database or service name)", "z": plain size in bytes, "e": "engine or null"}]. Names and sizes only, never a path, a secret or a fingerprint.
-- A run made before this column has none (null): the page says so, and the tool restore_from_backup still opens the set itself.
alter table backup_runs add column contents text check (contents is null or length(contents) <= 200000);
