-- A person whose access ended in the hub (the logout token says access_ended): while this is set, no key, session or password of the account counts. A new sign-in through the hub with a role clears it.
alter table users add column hub_ended_at timestamptz;
