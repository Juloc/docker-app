-- A person of the central sign-in can be joined to an account the app already has (docs/SIGN-IN-WITH-HUB.md).
--   users.hub_linked   the hub_sub was JOINED to an account of the app: the account keeps its password, its second factor, its role and its place in the list of people
--   users.hub_name     the hub person's name at the join, so the person sees whose hub account is connected
--   users.hub_issuer   the address of the hub the account was joined at: its hub_sub counts only while the app is connected to that hub (another hub may use the same id for somebody else)
--   users.outside      no password and no authenticator here: a person of the hub that was NOT joined, or a person of the outside provider
--   hub_joins          a sign-in through the hub that is finished at the hub and waits for one press here (join, or start new); ten minutes, single use
--                      token_hash   SHA-256 of the value of the browser's cookie (256 random bits), so the row is bound to the browser that began it
--                      issuer, sub, sid, role, name, hint (sealed ID token), auth_time   which hub vouched, and for what; a row of a hub the app is no longer connected to is not found
--                      user_id      the account the question named last; with "connect" the account that asked from its own settings, and nobody else may answer
--                      have_account the person said they have an account here: nobody new is made for this row any more
--                      window_hash  the single-use code that hands the row from a frame to a window of its own
alter table users add column hub_linked boolean not null default false;
alter table users add column hub_name text;
alter table users add column hub_issuer text;
alter table users add constraint users_hub_linked_sub check (not hub_linked or hub_sub is not null);
alter table users drop column outside;
alter table users add column outside boolean generated always as ((hub_sub is not null and not hub_linked) or oidc_sub is not null) stored;

create table hub_joins (
  id            uuid primary key,
  token_hash    text not null unique,
  issuer        text not null,
  sub           text not null,
  sid           text not null,
  role          text not null,
  name          text not null,
  hint          text,
  auth_time     timestamptz,
  user_id       uuid references users (id) on delete cascade,
  connect       boolean not null default false,
  have_account  boolean not null default false,
  window_hash   text,
  back          text,
  expires_at    timestamptz not null
);
create index hub_joins_expires_idx on hub_joins (expires_at);
