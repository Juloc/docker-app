-- Quiet hours (decision 783, SHELL-05): a notification that is not urgent and is stored inside a person's quiet hours is held back from the phone's push and told ONCE at the window's end.
-- The settings themselves (on or off, from, to, the weekdays) are the person's own settings (user_settings); this only marks the rows that wait.
-- held_until  when the window ends: null = nothing waits (the push went at once, or it is told already); the bell shows the row the moment it is stored, only the push waits.
--             The summary worker claims the rows whose time has come in ONE statement (it sets the column to null), so a summary is never sent twice, also not after a restart.
alter table notifications add column held_until timestamptz;
create index notifications_held on notifications (held_until) where held_until is not null;
