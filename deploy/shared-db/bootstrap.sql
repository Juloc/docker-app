-- The shared PostgreSQL server's first set-up (DESIGN 5.1 and 5.2): run ONCE by the server's first user, from psql, on the server that stands in for the machine's shared one:
--   psql -U <first user> -v installer_password=... -v julos_password=... -v docker_password=... -v proxy_password=... -f bootstrap.sql
-- (the passwords are values nobody keeps in a file of a repository). Every statement ends with a semicolon and a line break; the tests run this very file on a throwaway server.
-- Nothing here is run by the docker app: the first line of the machine runs it.

-- the installer makes users and databases and nothing else; it cannot act as a user it did not make, so the core's databases stay out of its reach
create role installer login createrole createdb nosuperuser noinherit connection limit 5 password :'installer_password';
-- sizes and connection counts of databases it cannot open
grant pg_read_all_stats to installer with inherit true, set false;

-- the core's own users and databases: ordinary users, made by the first user, not by the installer
create role julos login nosuperuser password :'julos_password';
create database julos owner julos;
revoke all on database julos from public;
create role docker login nosuperuser password :'docker_password';
create database docker owner docker;
revoke all on database docker from public;
create role proxy login nosuperuser password :'proxy_password';
create database proxy owner proxy;
revoke all on database proxy from public;

-- an app's user opens its own database and no other, not even the server's default ones; the installer needs one to connect to
revoke connect on database postgres from public;
revoke connect on database template1 from public;
grant connect on database postgres to installer;
