-- docker app (docs/DECISIONS.md 146): which versions of a stack have run. The way back goes to the newest version below the current one that ran, not to one that was only saved (a roll-out that was refused, a guard that took it back).
alter table stack_versions add column ran_at timestamptz;
-- what ran before this column: the version that runs now and every version that was left (the way it was left sets its fingerprints)
update stack_versions v set ran_at = v.created_at
  where v.digests <> '{}'::jsonb or exists (select 1 from stacks s where s.id = v.stack_id and s.current_version = v.version);
