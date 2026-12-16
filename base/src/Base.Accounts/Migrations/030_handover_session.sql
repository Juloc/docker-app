-- A hand-over code dies with the session that made it (decision 759, review): the row names that session, and ends with it (on delete cascade), so ending a person's sessions ends their codes too.
-- Codes live 60 seconds; the ones of before are dropped.
delete from frame_handovers;
alter table frame_handovers add column session_id uuid not null references sessions (id) on delete cascade;
create index frame_handovers_user_idx on frame_handovers (user_id, expires_at);
