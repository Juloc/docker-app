-- The start app's own table. The people and their sessions come from the accounts' migrations, which run before this one.
create table sk_items (
  id          uuid primary key,
  -- a person's items go with the person (AUTH-12): deleting the person deletes what they wrote
  user_id     uuid not null references users (id) on delete cascade,
  title       text not null,
  note        text not null default '',
  done        boolean not null default false,
  created_at  timestamptz not null default now()
);
-- the list reads the newest first along this index, by cursor
create index sk_items_user_idx on sk_items (user_id, id desc);
