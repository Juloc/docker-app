-- docker app, decision 216: the pictures of an app of the family's catalog (its icon and up to 6 screenshots), read from the app's repository at the tag of its newest version by the catalog build and kept here; the store never reaches another address for them.
create table app_catalog_assets (
  app          text not null,
  kind         text not null check (kind in ('icon', 'shot')),
  idx          int not null check (idx between 0 and 5),
  content_type text not null check (content_type in ('image/png', 'image/webp', 'image/jpeg', 'image/svg+xml')),
  bytes        bytea not null check (octet_length(bytes) between 1 and 262144),
  sha256       text not null check (sha256 ~ '^[0-9a-f]{64}$'),
  caption      text check (caption is null or length(caption) <= 200),
  primary key (app, kind, idx)
);
