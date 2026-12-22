-- docker app, decision 207: a volume can hold a database's folder beside an app's files. A point's copy of such a volume leaves those folders out, and putting it back must not remove or write them.
alter table update_point_files add column keep text[];
