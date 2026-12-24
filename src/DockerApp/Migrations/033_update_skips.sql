-- Decision 257: an update a person skipped. The target names the new image (its reference, with the version's word, so that a tag that moves again is another one); the next newer one is offered by itself.
create table update_skips (
  stack   text not null check (length(stack) between 1 and 63),
  target  text not null check (length(target) between 1 and 500),
  version text not null check (length(version) between 1 and 100),
  who     text not null,
  at      timestamptz not null default now(),
  primary key (stack, target)
);
