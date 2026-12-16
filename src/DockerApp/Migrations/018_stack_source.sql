-- docker app, decision 184: a stack installed from an entry of a source of apps keeps where it came from. source_id is the source (no foreign key: the source may be removed later and the app stays),
-- source_name its name at the install, for the lists. A stack of the catalog or a person's own file has neither.
alter table stacks add column source_id uuid;
alter table stacks add column source_name text check (source_name is null or length(source_name) <= 50);
