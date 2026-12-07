-- People who come in by themselves (decision 401, AUTH-11): two more states of a person.
-- "registering": a stranger began the registration (name, password, key) and has not finished it; nobody can sign in with it, the people list does not show it, and it is removed after an hour.
-- "pending": the registration is finished and an administrator has to approve it (the mode "approval"); nobody can sign in with it until then.
alter table users drop constraint users_state_check;
alter table users add constraint users_state_check check (state in ('active', 'blocked', 'invited', 'registering', 'pending'));
create index users_registering_idx on users (created_at) where state = 'registering';
