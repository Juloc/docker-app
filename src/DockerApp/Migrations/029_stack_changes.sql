-- docker app, decision 205: what a tool changed in a stack that has a one-button way back (the undo of restore_stack_version, rollback_stack, down_stack and uninstall_app works from the id of its row alone).
-- kind: version (from_version ran before, to_version after), down (the stack was taken down), uninstall (the app was taken away; address is the host it had). A row is a note, never data: nothing refers to it.
create table stack_changes (
  id           uuid primary key,
  kind         text not null check (kind in ('version', 'down', 'uninstall')),
  stack        text not null,
  from_version int,
  to_version   int,
  address      text,
  created_at   timestamptz not null default now()
);
