-- docker app 0.2.0-dev.4 (docs/DECISIONS.md 80): a fixed container_name is an exception kind too (value: the name). Only the list of kinds of 003_stack_exceptions.sql grows; a migration is never edited, so the check is replaced here.
alter table stack_exceptions drop constraint stack_exceptions_kind_check;
alter table stack_exceptions add constraint stack_exceptions_kind_check
  check (kind in ('bind_mount', 'cap_add', 'device', 'security_opt', 'port', 'network_mode', 'socket', 'container_name'));
