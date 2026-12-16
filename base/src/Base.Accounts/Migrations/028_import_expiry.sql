-- An import that is not finished expires (decision 757): users.imported_at is when the person was imported. After BaseAppOptions.ImportValidFor (30 days by default) the old hash is no longer read,
-- the sign-in answers as for any wrong password, and the person is made an invited one (no hash, no link yet), so an administrator sends an invitation.
alter table users add column imported_at timestamptz;
update users set imported_at = now() where imported;
