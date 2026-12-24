-- docker app, decision 253: what a person or a tool said about a version of a catalog app: held (offered and started by nobody), or released (needed only when dev versions need a release, decision 255).
create table app_version_marks (
  app       text not null check (length(app) <= 40),
  version   text not null check (length(version) <= 40),
  mark      text not null check (mark in ('held', 'released')),
  who_kind  text not null,
  who_id    text not null,
  chat      text,
  at        timestamptz not null default now(),
  primary key (app, version)
);
