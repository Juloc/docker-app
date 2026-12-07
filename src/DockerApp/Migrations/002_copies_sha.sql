-- docker app V1, slice 3a (docs/DECISIONS.md 69): a copy of a volume is a tar.gz in the machine's backup folder with a sha256 beside it; the fingerprint is kept in the row too,
-- so a restore can say which file it checks against. The line of the history finds its copy quickly (the page of the history joins them).
alter table copies add column sha256 text check (sha256 is null or sha256 ~ '^[0-9a-f]{64}$');
create index history_copy on history (copy_id) where copy_id is not null;
