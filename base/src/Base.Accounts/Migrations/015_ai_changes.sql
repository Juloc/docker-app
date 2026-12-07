-- What an AI changed through the tool door, with before and after, and what it deleted (decision 375, TOOL-06): the person sees both on "what my AI did", may undo a change or restore a deleted row, and the administrators get one batched notice.
-- Both are written inside the transaction of the write they tell about, beside its history line, so a change is never made without them and a rolled-back change leaves nothing.
-- ai_changes  one row per change a call recorded (a tool that records nothing gets one plain row, so no write is missing)
--   call_line  the id of the history line (account_audit) of the call; the history trims its lines, this table does not look at them
--   before_json, after_json  the thing as it was and as it is, secrets taken out and cut to a size; null before a create and after a delete
--   archive_id  the archived row of a delete (below); null for any other change
--   noticed    the batched notice for this change was sent (the worker marks a person's rows after the notice went out)
-- ai_archive  the rows a tool deleted, as the app's delete service gave them (never filtered), kept for the setting ai.keepDays (90 days by default) and then purged by a hosted worker
--   tool         the delete tool, which names the restore service
--   restored_at  set by the one press of Restore that claimed the row; a second press finds it set and does nothing
-- Both belong to one person and every statement names that person (DATA-03); the rows of a deleted person go with them.
create table ai_changes (
  id          bigint generated always as identity primary key,
  user_id     uuid not null references users (id) on delete cascade,
  call_line   bigint not null,
  at          timestamptz not null,
  tool        text not null,
  kind        text not null,
  entity      text not null,
  entity_id   text not null,
  before_json jsonb,
  after_json  jsonb,
  archive_id  uuid,
  noticed     boolean not null default false
);
create index ai_changes_user_idx on ai_changes (user_id, id desc);
create index ai_changes_unnoticed_idx on ai_changes (user_id, at) where not noticed;
create index ai_changes_at_idx on ai_changes (at);

create table ai_archive (
  id           uuid primary key,
  user_id      uuid not null references users (id) on delete cascade,
  at           timestamptz not null,
  tool         text not null,
  entity       text not null,
  entity_id    text not null,
  content      jsonb not null,
  restored_at  timestamptz
);
create index ai_archive_user_idx on ai_archive (user_id, at desc);
create index ai_archive_at_idx on ai_archive (at);
