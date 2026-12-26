-- Groups of people (a household), decision 906. The names are prefixed (person_) because an app may own a table named groups or shares of its own.
-- outside_id is for a group that comes from the hub later; a group made here has none.
create table person_groups (
  id          uuid primary key,
  name        text not null check (length(name) between 1 and 60),
  outside_id  text,
  created_at  timestamptz not null,
  updated_at  timestamptz not null,
  created_by  uuid references users (id) on delete set null,
  updated_by  uuid references users (id) on delete set null
);

create table person_group_members (
  group_id    uuid not null references person_groups (id) on delete cascade,
  user_id     uuid not null references users (id) on delete cascade,
  created_at  timestamptz not null,
  updated_at  timestamptz not null,
  created_by  uuid references users (id) on delete set null,
  updated_by  uuid references users (id) on delete set null,
  primary key (group_id, user_id)
);
create index person_group_members_user on person_group_members (user_id, group_id);

-- The ONE place that says who is in whose own group: two different ACTIVE people with at least one group in common (a pair comes once per common group,
-- so ask with exists). The directory, the refusal of a share and every access through a share ask this view.
create view person_peers as
  select a.user_id as person_id, b.user_id as peer_id
  from person_group_members a
  join person_group_members b on b.group_id = a.group_id and b.user_id <> a.user_id
  join users p on p.id = a.user_id and p.state = 'active'
  join users q on q.id = b.user_id and q.state = 'active';

-- One named thing shared by its owner with one person, read-only or read-and-write (decision 907). kind and item are the app's words; the base knows no
-- table behind them, so the owner is part of the key: what a receiver shares "on" is a row of their own and never matches the true owner of the thing.
create table person_shares (
  owner_id    uuid not null references users (id) on delete cascade,
  person_id   uuid not null references users (id) on delete cascade,
  kind        text not null check (length(kind) between 1 and 40),
  item        text not null check (length(item) between 1 and 200),
  may_write   boolean not null,
  created_at  timestamptz not null,
  updated_at  timestamptz not null,
  created_by  uuid references users (id) on delete set null,
  updated_by  uuid references users (id) on delete set null,
  primary key (owner_id, kind, item, person_id),
  check (owner_id <> person_id)
);
create index person_shares_person on person_shares (person_id, kind);

-- What was shared and taken back, when and by whom. Only ever added to; the lines of a person go with the person.
create table person_share_log (
  id          bigint generated always as identity primary key,
  owner_id    uuid not null references users (id) on delete cascade,
  person_id   uuid not null references users (id) on delete cascade,
  kind        text not null,
  item        text not null,
  action      text not null check (action in ('on', 'off')),
  may_write   boolean not null,
  created_at  timestamptz not null,
  updated_at  timestamptz not null,
  created_by  uuid references users (id) on delete set null,
  updated_by  uuid references users (id) on delete set null
);
create index person_share_log_owner on person_share_log (owner_id, id);
create index person_share_log_person on person_share_log (person_id);

-- The ONE set-based answer to "what may this person reach of this kind": every check of the base asks it, and an app joins it in its own list query on the
-- TRUE owner of its row (join person_shared_with($1, 'list') s on s.owner_id = l.user_id and s.item = l.id::text). A share counts only while the two have a
-- group in common and both are active; nothing has to be cleaned up for it to stop (a share of two who lose their last common group is deleted as well,
-- so that it never comes back).
create function person_shared_with(p_person uuid, p_kind text) returns table (owner_id uuid, item text, may_write boolean, created_at timestamptz)
language sql stable as $$
  select s.owner_id, s.item, s.may_write, s.created_at from person_shares s
  where s.person_id = p_person and s.kind = p_kind
    and exists (select 1 from person_peers p where p.person_id = s.person_id and p.peer_id = s.owner_id)
$$;
