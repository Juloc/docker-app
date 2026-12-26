-- Decision 916: the read-only Paperless reader. Every row names its person (DATA-03) and goes with the person (AUTH-12).
create table paperless_connections (
  user_id       uuid primary key references users (id) on delete cascade,
  -- new at every connect: a job that opened an older one writes nothing any more
  id            uuid not null,
  -- the address the token was tested with: a token is never sent to another one
  base_url      text not null,
  -- sealed with the base's RowSecret, bound to this table, column and person
  token_sealed  text not null,
  created_at    timestamptz not null
);

create table paperless_searches (
  user_id          uuid not null references users (id) on delete cascade,
  kind             text not null,
  enabled          boolean not null,
  type_pattern     text not null,
  text_filter      text not null,
  -- the cursor: what was changed after cursor_modified is still to be looked at, and inside a run what has a higher id than cursor_id
  cursor_modified  timestamptz,
  cursor_id        bigint not null default 0,
  cursor_types     text not null default '',
  -- a run that is not over: when it began and the newest change the Paperless had then
  run_started      timestamptz,
  run_horizon      timestamptz,
  run_new          int not null default 0,
  -- whether the run has its horizon and types; the job that works on the run claims it here, and only that one writes
  run_prepared     boolean not null default false,
  run_id           uuid,
  last_run_at      timestamptz,
  last_new         int not null default 0,
  -- a code only (never a message that could hold an address or a token)
  last_error       text,
  primary key (user_id, kind)
);

create table paperless_documents (
  user_id      uuid not null references users (id) on delete cascade,
  kind         text not null,
  document_id  bigint not null,
  state        text not null check (state in ('waiting', 'taken', 'rejected', 'again', 'failed')),
  code         text,
  tries        int not null default 0,
  title        text not null,
  created      date,
  modified     timestamptz,
  updated_at   timestamptz not null,
  primary key (user_id, kind, document_id)
);
