-- Freed tools (1.3, TOOL-03): what ONE person decided about the write tools of this app. Without a row a tool asks first (the default): an AI that calls it through the tool door gets "approval needed". The app keeps the list because the app enforces it.
--   tool      the name of the tool (the class name in snake case, TOOL-01); the table knows no catalogue, the gate looks the tool up and only a routine one counts
--   mode      free         the tool runs when the AI calls it
--             do_and_tell  it runs, the history says "an AI did this" and the person may undo it (only for a tool that names its undo)
--   freed_at  when the person decided
-- Freeing needs a fresh proof of who the person is (a step-up, AUTH-15); taking it back does not. The rows of a person who is deleted go with them.
create table freed_tools (
  user_id   uuid not null references users (id) on delete cascade,
  tool      text not null,
  mode      text not null check (mode in ('free', 'do_and_tell')),
  freed_at  timestamptz not null,
  primary key (user_id, tool)
);
