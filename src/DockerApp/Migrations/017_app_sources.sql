-- docker app, decision 182: the store accepts apps from other sources, added by hand by an administrator. A source is the https address of a folder of a repository (a branch, a folder in it), optionally with a token that is sealed
-- with the base's SecretBox (bound to the id of its row, never shown again). Its entries are the files that were read from it at the last fetch, one row per file: the parsed fields, the Compose text and the state (or the error) of the file.
create table app_sources (
  id            uuid primary key,
  name          text not null check (length(name) between 1 and 50),
  url           text not null check (length(url) between 9 and 300),
  branch        text not null default 'main' check (length(branch) between 1 and 100),
  folder        text not null default '' check (length(folder) <= 200),
  token_sealed  bytea,                                                         -- the token, sealed; null for a public source
  state         text not null default 'new' check (state in ('new', 'ok', 'error')),
  last_fetch_at timestamptz,
  last_error    text check (last_error is null or length(last_error) <= 300),  -- a fixed word and a short reason, never the token
  added_at      timestamptz not null default now(),
  added_by      text not null check (length(added_by) between 1 and 64)
);
create unique index app_sources_name on app_sources (lower(name));
create unique index app_sources_place on app_sources (url, branch, folder);

create table app_source_entries (
  source_id   uuid not null references app_sources (id) on delete cascade,
  path        text not null check (length(path) between 1 and 300),             -- the file, relative to the folder of the source
  app_id      text check (app_id is null or length(app_id) between 1 and 63),   -- null when the file could not be read far enough
  name        text check (name is null or length(name) <= 100),
  tagline     text check (tagline is null or length(tagline) <= 300),
  description text check (description is null or length(description) <= 4000),
  category    text check (category is null or length(category) <= 40),
  icon_url    text check (icon_url is null or length(icon_url) <= 500),
  homepage    text check (homepage is null or length(homepage) <= 500),
  compose     text not null default '',
  fields      jsonb not null default '{}',                                       -- the parsed block, as the entry says it
  state       text not null check (state in ('ok', 'needs_grant', 'error')),
  error       text check (error is null or length(error) <= 600),
  primary key (source_id, path)
);
create index app_source_entries_app on app_source_entries (app_id) where app_id is not null;
