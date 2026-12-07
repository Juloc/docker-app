-- Messages to the hub (CONTRACT-04, decision 404, contract stage 3 "Push", step H5): the outbox of what an app tells people through the hub
-- (POST /api/apps/notify with the app key of scope notify). The app's code puts a message here IN ITS OWN TRANSACTION (HubMessages.QueueAsync), so a message exists
-- exactly when the write that caused it exists; a worker sends it later and marks it. Nothing here is a secret, but the text is the app's: it is deleted a week after
-- it was sent or dropped, and a waiting message older than a day is dropped (a message nobody could send for a day is not news any more).
--   state       waiting (to be sent), done (the hub answered 200) or dropped (never sent: expired, pushed out by newer ones, refused by the hub, the hub was unlinked)
--   attempts    how many sends failed so far (the backoff grows with it); next_at is when the next try may be made
--   last_code   a fixed word: the hub's error code (a-z, digits, underscore) or ours (unreachable, redirect, hub_error, expired, queue_full, unlinked); never a text of the hub
--   result      what the hub answered, reduced to {"results":[{"person":..,"delivered":..}],"dropped":..}; null for a message not done
create table hub_messages (
  id               bigint generated always as identity primary key,
  kind             text not null check (char_length(kind) between 1 and 40),
  title            text not null check (char_length(title) between 1 and 60),
  body             text not null check (char_length(body) <= 200),
  href             text check (char_length(href) <= 200),
  audience_person  text check (char_length(audience_person) <= 100),
  audience_role    text check (char_length(audience_role) <= 64),
  dedupe           text check (char_length(dedupe) <= 100),
  state            text not null default 'waiting' check (state in ('waiting', 'done', 'dropped')),
  attempts         int not null default 0,
  created_at       timestamptz not null,
  next_at          timestamptz not null,
  updated_at       timestamptz not null,
  last_code        text check (char_length(last_code) <= 40),
  result           jsonb,
  check ((audience_person is null) <> (audience_role is null))
);
create index hub_messages_waiting on hub_messages (next_at, id) where state = 'waiting';
create index hub_messages_updated on hub_messages (updated_at desc, id desc);
