-- docker app, decision 208: the image recipes (a name and tag, and where the files come from) and their builds on this machine.
create table image_recipes (
  id           uuid primary key,
  name         text not null,
  tag          text not null,
  source       text not null check (source in ('text', 'github')),
  url          text,
  branch       text,
  folder       text,
  dockerfile   text,
  place        text not null default 'machine' check (place in ('machine', 'github')),
  created_at   timestamptz not null default now(),
  created_by   text not null,
  created_kind text not null check (created_kind in ('person', 'ai')),
  updated_at   timestamptz not null default now(),
  updated_by   text not null,
  updated_kind text not null check (updated_kind in ('person', 'ai')),
  unique (name, tag)
);

-- one row per build; the log (masked, capped) is kept only for the newest build of a recipe. image_id of an ok build says "this image came from this recipe".
create table image_builds (
  id         bigint generated always as identity primary key,
  recipe_id  uuid not null references image_recipes(id) on delete cascade,
  image      text not null,
  job        bigint,
  state      text not null check (state in ('queued', 'running', 'ok', 'failed', 'stopped', 'interrupted')),
  actor_kind text not null,
  actor      text not null,
  queued_at  timestamptz not null default now(),
  started_at timestamptz,
  ended_at   timestamptz,
  size       bigint,
  image_id   text,
  step       text,
  code       text,
  log        jsonb
);
create index image_builds_recipe on image_builds (recipe_id, id desc);

-- what a save replaced: the earlier texts of a recipe (the newest 20 are kept) and the note the undo of a tool's save works from. before null: that save made the recipe; after: the fingerprint it left.
create table image_recipe_revisions (
  id         uuid primary key,
  recipe_id  uuid not null references image_recipes(id) on delete cascade,
  before     jsonb,
  after      text not null,
  saved_at   timestamptz not null default now(),
  saved_by   text not null,
  saved_kind text not null check (saved_kind in ('person', 'ai'))
);
create index image_recipe_revisions_recipe on image_recipe_revisions (recipe_id, saved_at desc);
