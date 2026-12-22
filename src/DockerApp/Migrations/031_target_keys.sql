-- docker app, decision 210: where the key of a target's sets lies. 'recovery': only the recovery key opens them away from this machine. 'beside': a key file lies next to the sets. 'none' (no encryption) is kept free in the data and not built.
alter table backup_targets add column key_mode text not null default 'recovery' check (key_mode in ('recovery', 'beside', 'none'));
-- whether a key file of ours lies on the target now (what the last apply did)
alter table backup_targets add column key_there boolean not null default false;
-- the NAS is at home: the new default for it (the owner's choice, 22 Dec)
update backup_targets set key_mode = 'beside' where source = 'nas';
