-- The file part (2.0, decision 407, FILE-01 to FILE-05): files a person keeps in the app, and the links that share one outward.
-- files
--   id          random, also the name on disk (BASE_DATA/files/<2 hex>/<2 hex>/<id>): the person's file name is never a path
--   user_id     whose it is; every statement names it (DATA-03); the person's deletion takes the rows (the sweep removes the bytes)
--   owner_key   the app's own label of what the file is attached to ("item:42"); empty for a file of the person alone. It is a label, never an authority: the owner is user_id
--   name        the file name as shown, cleaned (never used as a path, never the base of a header without encoding)
--   media_type  what the first bytes say it is (a small list; else application/octet-stream): the only type a download is served as
--   declared_type  what the browser said; kept to compare, never served
--   size, sha256  counted and hashed while the file was written
--   deleted_at  a soft delete; the purge removes the bytes and the row a day later
create table files (
  id            uuid primary key,
  user_id       uuid not null references users (id) on delete cascade,
  owner_key     text not null default '',
  name          text not null,
  media_type    text not null,
  declared_type text not null default '',
  size          bigint not null check (size >= 0),
  sha256        bytea not null,
  created_at    timestamptz not null default now(),
  deleted_at    timestamptz
);
create index files_person on files (user_id, owner_key, created_at desc) where deleted_at is null;
create index files_deleted on files (deleted_at) where deleted_at is not null;

-- file_links: a link that shares one file outward (the public door /f/<token>)
--   token_hash  SHA-256 of the 256-bit random token; the token is shown once and never stored
--   expires_at  required; max_downloads null: no limit; downloads counts the requests that were served
--   revoked_at  taken back; a revoked, expired or used-up link is a 404 at the door, the same as one that never existed
create table file_links (
  id            uuid primary key,
  file_id       uuid not null references files (id) on delete cascade,
  user_id       uuid not null references users (id) on delete cascade,
  token_hash    bytea not null unique,
  created_at    timestamptz not null default now(),
  expires_at    timestamptz not null,
  max_downloads int check (max_downloads is null or max_downloads > 0),
  downloads     int not null default 0,
  revoked_at    timestamptz
);
create index file_links_file on file_links (file_id, user_id);
