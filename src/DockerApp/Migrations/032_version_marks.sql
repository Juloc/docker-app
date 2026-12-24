-- docker app, decisions 253 to 256: what a person or a tool said about a version of a catalog app: held (offered and started by nobody), or released (needed when new dev versions need a release). With why, and who: the person, the name of the access
-- (a key or token) and the chat when the caller had one. The two switches of that rule are settings of the installation (instance_settings), off until a person turns them on.
create table app_version_marks (
  app       text not null check (length(app) <= 40),
  version   text not null check (length(version) <= 40),
  mark      text not null check (mark in ('held', 'released')),
  reason    text not null check (length(reason) between 3 and 200),
  who_kind  text not null,
  who_id    text not null,
  access    text,
  chat      text,
  at        timestamptz not null default now(),
  primary key (app, version)
);
