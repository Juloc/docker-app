-- docker app, decision 187: a backup before every update. A "pre-update point" belongs to one job of a stack: the version that ran before and the version rolled out, and its files (a dump of each database, or the copy of
-- a volume that is made by the existing volume copy and kept in `copies`). The files live in the machine's backup folder (0600) and go away with the copies after their days (decision 62); the rows stay, marked removed.
create table update_points (
  id             uuid primary key,
  job            text not null check (job ~ '^[0-9a-f]{32}$'),
  stack          text not null check (stack ~ '^[a-z0-9][a-z0-9_-]{0,62}$'),
  version_before int not null check (version_before >= 1),
  version_after  int not null check (version_after >= 1),
  created_at     timestamptz not null,
  expires_at     timestamptz not null,
  removed_at     timestamptz,
  check (expires_at > created_at)
);
create index update_points_stack on update_points (stack, created_at desc);
create index update_points_expiring on update_points (expires_at) where removed_at is null;

create table update_point_files (
  id         uuid primary key,
  point_id   uuid not null references update_points (id) on delete cascade,
  kind       text not null check (kind in ('db_own', 'db_shared', 'volume')),
  name       text not null check (length(name) between 1 and 200),      -- the volume, the service of the stack's own database, or the database of the shared server
  engine     text check (engine is null or engine in ('postgres', 'mariadb', 'mysql')),
  path       text check (path is null or length(path) between 1 and 500),
  size_bytes bigint not null default 0 check (size_bytes >= 0),
  sha256     text check (sha256 is null or sha256 ~ '^[0-9a-f]{64}$'),
  copy_id    uuid                                                       -- a volume's copy in `copies`
);
create index update_point_files_point on update_point_files (point_id);
