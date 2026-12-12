-- docker app 0.2.0-dev.13 (docs/DECISIONS.md 118): joining a named, existing external network is an exception kind too (value: the network's name). Only the list of kinds grows; a migration is never edited, so the check is replaced here.
alter table stack_exceptions drop constraint stack_exceptions_kind_check;
alter table stack_exceptions add constraint stack_exceptions_kind_check
  check (kind in ('bind_mount', 'cap_add', 'device', 'security_opt', 'port', 'network_mode', 'socket', 'container_name', 'network'));
