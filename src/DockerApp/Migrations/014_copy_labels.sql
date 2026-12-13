-- docker app (docs/DECISIONS.md 150): the Compose project and volume key of the volume a copy was made of, so a restore gives the new volume its labels back and its stack protection with them. Additive (two nullable columns): an older image still starts on this database and ignores them; old rows have none.
alter table copies add column stack_project text;
alter table copies add column stack_volume text;
