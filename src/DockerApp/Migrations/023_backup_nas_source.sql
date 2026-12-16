-- docker app, decision 188 (addendum 3): the NAS as a backup target that the NAS app's door hands out. `source` says where a row comes from: 'own' (typed here, the default) or 'nas' (made from the NAS app's door).
-- A nas row is an sftp row: host, port, user, path (= "/" + the door's folder) and the pinned host key come from the door; its password is sealed in `connection_keys` under 'backup-target:<uuid>' as for every sftp row.
-- The NAS app's address and key are NOT here: they are the app connection of the base (`app_connections`, key sealed). At most one nas row. `last_code` is the fixed code the last run ended that target with (null: it went well).
alter table backup_targets add column source text not null default 'own' check (source in ('own', 'nas'));
alter table backup_targets add column last_code text check (last_code is null or length(last_code) between 1 and 40);
alter table backup_targets add constraint backup_targets_nas_check check (source <> 'nas' or kind = 'sftp');
create unique index backup_targets_one_nas on backup_targets ((true)) where source = 'nas';
