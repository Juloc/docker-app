-- docker app, decision 188 (review): what a set does not hold and what changed while it was read are kept with the run, so the page can say it (the manifest in the set says the same, encrypted).
-- Both are JSON lists: skipped = [{"item": "...", "reason": "..."}], changed = ["volume name", ...]. Names of containers and volumes only, never a path of the host.
alter table backup_runs add column skipped text check (skipped is null or length(skipped) <= 20000);
alter table backup_runs add column changed text check (changed is null or length(changed) <= 20000);
