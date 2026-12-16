-- People who come over from another system with their old password (decision 757, AUTH-01, AUTH-06).
-- users.imported   the person was imported (UserStore.CreateImportedAsync) and has not finished the second factor yet: the first right password
--                  sets up the authenticator in the same sign-in (nothing is a session before its first code), then the flag goes. While it is set the person
--                  is not an unfinished first setup (not deleted by it, listed in the people list) and counts as an account for AUTH-09 (the setup stays closed).
--                  The old hash stands in password_hash with its own prefix (aspnet-identity-v3$...) until that first sign-in replaces it by Argon2id.
-- sign_in_steps.purpose   'code' (the second step of a sign-in, as before) or 'setup' (the authenticator of an imported person): a token works only for its own purpose.
alter table users add column imported boolean not null default false;
alter table sign_in_steps add column purpose text not null default 'code' check (purpose in ('code', 'setup'));
