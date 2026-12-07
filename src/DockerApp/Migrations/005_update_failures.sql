-- docker app V1, slice 6 (docs/V1-BUILD.md, "Slice 6"): an update that failed and was taken back. The update window does not try the same target again (the stack and the images it was to run, as the
-- catalog or the registry named them) before the hold is over, so a bad version is not made again every night; a person's own "update now" ignores the mark, and a good update removes it.
-- The rows are the machine's, not a person's: the permission of the service is the owner check (DATA-03). The stack is its name, like the history's.
create table update_failures (
  stack     text not null check (length(stack) between 1 and 63),
  target    text not null check (length(target) between 1 and 400),   -- the new image references of the update, sorted and joined
  result    text not null check (length(result) between 1 and 100),   -- the fixed code it ended with (rolled_back, rollback_failed, not_running, copy_failed, ...)
  failed_at timestamptz not null default now(),
  primary key (stack, target)
);
create index update_failures_stack on update_failures (stack);
