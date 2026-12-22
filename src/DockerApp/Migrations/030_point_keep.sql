-- docker app, decision 207: a volume can hold a database's folder beside an app's files. A point's copy of such a volume leaves those folders out, and putting it back must not remove or write them.
alter table update_point_files add column keep text[];

-- a volume copy that leaves those folders out is not the whole volume: it is not put back by itself
alter table copies add column partial boolean not null default false;

-- the gaps of the machine backup a notice has told (stack, volume or folder, reason): each is told once, until the volume is backed up again
create table backup_told_gaps (
  stack  text not null check (length(stack) <= 200),
  item   text not null check (length(item) <= 600),
  reason text not null check (length(reason) <= 40),
  primary key (stack, item, reason)
);
