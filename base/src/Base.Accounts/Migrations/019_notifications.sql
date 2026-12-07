-- Notifications of a person (2.0, slice 11, decision 399, SHELL-05): what an app tells a person (the bell, the toast, later the phone's push).
-- user_id     whose it is; every statement names it (DATA-03); the person's deletion takes the rows
-- app         the id of the app that sent it: a hub that reads the notifications of several apps groups them by it
-- kind        the app's own word for the sort of notification (a plain id: lower case, digits, dot, dash, underscore)
-- key         optional: a notification with the same kind and key replaces the earlier one (a state that is told again, not a new line each time)
-- title, body plain text, never markup; link is a path of this server or an https address (checked when it is written and when it is shown)
-- level       info, ok, warn or danger
-- read_at     null while unread
-- A person keeps their newest 200: the write that adds one deletes the older ones (NotificationStore.Keep).
create table notifications (
  id         bigint generated always as identity primary key,
  user_id    uuid not null references users (id) on delete cascade,
  app        text not null,
  kind       text not null,
  key        text,
  title      text not null,
  body       text not null default '',
  link       text,
  level      text not null default 'info' check (level in ('info', 'ok', 'warn', 'danger')),
  created_at timestamptz not null default now(),
  read_at    timestamptz
);
create index notifications_person on notifications (user_id, id desc);
create index notifications_unread on notifications (user_id) where read_at is null;
