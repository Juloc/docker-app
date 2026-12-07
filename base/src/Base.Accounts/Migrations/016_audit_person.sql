-- The security history belongs to a person, not to a name (AUTH-10, decision 382). A name is free again once its person is deleted, and a new person with the
-- same name must never see the old one's sign-ins, addresses or the calls of their AI, nor undo what that AI did.
-- user_id  the person the line is about; set when the line is written (found by the name inside the insert), null when no person has that name
--          (a sign-in with an unknown name, the lines of the installer and of connect) and set to null when the person is deleted: their lines stay
--          in the administrators' full history and are nobody's own.
-- Old lines get the person of their name only when they are not older than that person: a line from before is a deleted namesake's.
alter table account_audit add column user_id uuid references users (id) on delete set null;
update account_audit a set user_id = u.id from users u where lower(u.name) = lower(a.user_name) and a.at >= u.created_at;
create index account_audit_person_idx on account_audit (user_id, id desc) where user_id is not null;
