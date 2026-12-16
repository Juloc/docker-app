-- docker app, decision 188 (addendum): the SFTP kind of a backup target (the NAS). An sftp row has host, port, user and the pinned host key ("<alg> SHA256:<base64 without padding>"); `path` stays the remote root folder.
-- The password is never in this table: it is sealed in `connection_keys` under 'backup-target:<uuid>', the way the other backup keys are.
alter table backup_targets drop constraint backup_targets_kind_check;
alter table backup_targets add constraint backup_targets_kind_check check (kind in ('folder', 'sftp'));
alter table backup_targets add column host      text check (host is null or length(host) between 1 and 253);
alter table backup_targets add column port      int  check (port is null or port between 1 and 65535);
alter table backup_targets add column user_name text check (user_name is null or length(user_name) between 1 and 64);
alter table backup_targets add column host_key  text check (host_key is null or length(host_key) between 1 and 120);
alter table backup_targets add constraint backup_targets_sftp_check check (kind <> 'sftp' or (host is not null and port is not null and user_name is not null and host_key is not null));

alter table connection_keys drop constraint connection_keys_name_check;
alter table connection_keys add constraint connection_keys_name_check check (name in ('caddy', 'machine-backup', 'machine-backup-wrapped', 'machine-backup-recovery')
  or name ~ '^backup-target:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$');
