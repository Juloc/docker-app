-- docker app V1, slice 0 (docs/V1-BUILD.md, "Tables"): the stacks the app keeps, their versions, what was done, and the copies made before something was lost.
-- The rows are the machine's, not a person's: the app is a single-owner tool, and the permission docker.read / docker.write of the service is the owner check (DATA-03).

-- a Compose project the app manages; the name is the Compose project name
create table stacks (
  id              uuid primary key,
  name            text not null unique check (name ~ '^[a-z0-9][a-z0-9_-]{0,62}$'),
  kind            text not null check (kind in ('family', 'foreign', 'core')),
  adopted_at      timestamptz not null default now(),
  current_version int check (current_version >= 1),                -- the version that runs (null: none yet)
  auto_update     boolean not null default true,                    -- the update window may update it (decision 60)
  address         text check (address is null or length(address) between 1 and 253),
  database        text check (database is null or length(database) between 1 and 63)
);

-- every state a stack has been in: the file, its settings (sealed), who made it and the image fingerprints it ran with
create table stack_versions (
  id          uuid primary key,                                      -- also the row the sealed settings are bound to (SecretBox)
  stack_id    uuid not null references stacks (id) on delete cascade,
  version     int  not null check (version >= 1),
  compose     text not null check (length(compose) between 1 and 262144),
  env         bytea,                                                 -- the .env text, sealed with the base's SecretBox (never plain)
  note        text not null default '' check (length(note) <= 500),
  author_kind text not null check (author_kind in ('person', 'ai', 'window', 'adopt')),
  author_id   text not null default '' check (length(author_id) <= 64),
  chat        text check (chat is null or length(chat) <= 100),
  digests     jsonb not null default '{}'::jsonb,                    -- service -> image fingerprint (repo digest), taken before the version was left
  created_at  timestamptz not null default now(),
  unique (stack_id, version)
);
alter table stacks add constraint stacks_current_fk foreign key (id, current_version) references stack_versions (stack_id, version);

-- what is kept before an action that loses something (decision 52, 62): a volume, a stack's files, a database dump
create table copies (
  id         uuid primary key,
  kind       text not null check (kind in ('volume', 'stack', 'database')),
  target     text not null check (length(target) between 1 and 200),
  path       text not null check (length(path) between 1 and 500),   -- in the machine's backup folder
  size_bytes bigint not null default 0 check (size_bytes >= 0),
  created_at timestamptz not null default now(),
  expires_at timestamptz not null,                                   -- seven days after it was made (decision 62)
  removed_at timestamptz,
  check (expires_at > created_at)
);
create index copies_expiring on copies (expires_at) where removed_at is null;

-- every action and Docker event; the stack is its name (not a key), so the line outlives the stack
create table history (
  id         bigint generated always as identity primary key,
  at         timestamptz not null default now(),
  who_kind   text not null check (who_kind in ('person', 'ai', 'window', 'docker')),
  who_id     text not null default '' check (length(who_id) <= 64),
  chat       text check (chat is null or length(chat) <= 100),       -- the chat of an AI
  action     text not null check (length(action) between 1 and 60),
  stack      text check (stack is null or length(stack) <= 63),
  target     text check (target is null or length(target) <= 200),
  result     text not null default '' check (length(result) <= 300),
  copy_id    uuid references copies (id) on delete set null,
  undo_state text check (undo_state is null or undo_state in ('available', 'done', 'expired'))
);
create index history_at on history (at desc);
create index history_stack on history (stack, at desc);
