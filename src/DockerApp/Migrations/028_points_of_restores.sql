-- docker app, decision 203: a restore from a machine backup makes a point of each stack first (its way back); its job is the id of the restore's job run and the stack, `restore-<job>-<stack>`, not the 32 letters of a deploy job.
alter table update_points drop constraint update_points_job_check;
alter table update_points add constraint update_points_job_check check (job ~ '^[0-9a-f]{32}$' or job ~ '^restore-[0-9]{1,18}-[a-z0-9][a-z0-9_-]{0,62}$');
