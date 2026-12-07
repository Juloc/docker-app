-- docker app V1, slice 3c (docs/DECISIONS.md 71): what the owner has allowed ONE stack to do although the check of its Compose file would refuse it (a folder of the machine, a capability,
-- a device, a security option, a published port, the host's network, the Docker socket). The check lets through only what matches a row here exactly.
-- The rows are the machine's, not a person's (see 001_stacks.sql): the permission docker.write of the service and the person in the browser are the owner check (DATA-03).
-- The stack is its NAME, not a key: an exception is granted while a stack is being taken over, before it has a row in `stacks`, and it is the same name afterwards.
create table stack_exceptions (
  id         uuid primary key,
  stack      text not null check (stack ~ '^[a-z0-9][a-z0-9_-]{0,62}$'),
  kind       text not null check (kind in ('bind_mount', 'cap_add', 'device', 'security_opt', 'port', 'network_mode', 'socket')),
  value      text not null check (length(value) between 1 and 500),     -- bind_mount: the host path; cap_add: the name; device: its path; security_opt: the value; port: the host port; network_mode: host; socket: the path of the socket
  target     text check (target is null or length(target) between 1 and 500),   -- bind_mount: the path in the container
  read_only  boolean not null default false,                            -- bind_mount: the grant covers only a read only use
  below      boolean not null default false,                            -- bind_mount: the folder and everything below it (the owner said so)
  granted_by text not null check (length(granted_by) between 1 and 64),
  granted_at timestamptz not null default now(),
  note       text not null default '' check (length(note) <= 500),
  check ((kind = 'bind_mount') = (target is not null)),
  check (kind = 'bind_mount' or (not read_only and not below))
);
create unique index stack_exceptions_one on stack_exceptions (stack, kind, value, coalesce(target, ''), read_only, below);
