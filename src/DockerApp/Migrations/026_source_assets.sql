-- docker app, decision 197: the images of an entry of a source (its icon and up to 6 screenshots), read at the fetch and kept here so the store never makes a request to a foreign address. Only png, webp and jpeg of at most 256 KB
-- (checked by their first bytes at the fetch); the rows of an entry are replaced with the entry at every fetch and go with it (and with its source).
create table app_source_assets (
  source_id    uuid not null,
  path         text not null,                                                   -- the file of the entry (app_source_entries.path)
  kind         text not null check (kind in ('icon', 'shot')),
  idx          int not null check (idx between 0 and 5),                        -- 0 for the icon; the order among the kept screenshots
  content_type text not null check (content_type in ('image/png', 'image/webp', 'image/jpeg')),
  bytes        bytea not null check (octet_length(bytes) between 1 and 262144),
  sha256       text not null check (sha256 ~ '^[0-9a-f]{64}$'),
  caption      text check (caption is null or length(caption) <= 200),
  primary key (source_id, path, kind, idx),
  foreign key (source_id, path) references app_source_entries (source_id, path) on delete cascade
);
