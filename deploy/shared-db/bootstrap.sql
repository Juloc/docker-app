-- The shared PostgreSQL server's first set-up (DESIGN 5.1 and 5.2): run ONCE by the server's first user, from psql, on the server that stands in for the machine's shared one:
--   psql -U <first user> -f bootstrap.sql
-- At the end it asks four times for a password (\password: typed at the terminal, hashed by psql, so no password is on a command line, in the shell history, in the process list or in a file of a repository).
-- Every statement ends with a semicolon and a line break; the tests run this very file on a throwaway server (the \password lines become a statement there).
-- Nothing here is run by the docker app: the first line of the machine runs it.

-- stop at the first error: a half-run set-up must not look like a whole one
\set ON_ERROR_STOP on

-- the installer is safe only by the rules of PostgreSQL 16 and later (a user that makes users no longer gets power over them), so an older server is refused
do $$ begin if current_setting('server_version_num')::int < 160000 then raise exception 'PostgreSQL 16 or newer is needed (the rights of a user that makes users changed in 16)'; end if; end $$;

-- the installer makes users and databases and nothing else; it cannot act as a user it did not make, so the core's databases stay out of its reach.
-- It reads no sizes through a wide right: it acts as each app user it made (pg_database_size) and sees only the database names of the activity view, never a query text.
create role installer login createrole createdb nosuperuser noinherit connection limit 5;

-- the core's own users and databases: ordinary users, made by the first user, not by the installer
create role julos login nosuperuser;
create database julos owner julos;
revoke all on database julos from public;
create role docker login nosuperuser;
create database docker owner docker;
revoke all on database docker from public;
create role proxy login nosuperuser;
create database proxy owner proxy;
revoke all on database proxy from public;

-- an app's user opens its own database and no other, not even the server's default ones; the installer needs one to connect to
revoke connect on database postgres from public;
revoke connect on database template1 from public;
grant connect on database postgres to installer;

-- the passwords come last, after everything is made: a typo here leaves a finished set-up that only lacks passwords (docs/SHARED-DATABASE.md says how to set them again),
-- never a half-made one that a second run would trip over. \password asks twice, so a typo is caught by the second asking.
\password installer
\password julos
\password docker
\password proxy
