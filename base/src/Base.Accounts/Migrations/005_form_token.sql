-- The token of plain forms (SEC-04, 1.0): a form cannot send the header X-Base, so the page carries a secret of the session in a hidden field and the
-- server compares it in constant time. It is random, belongs to the session row and dies with it. Like the cookie it is a secret, but it is
-- only ever sent to the browser that holds the session.
-- Existing sessions get one here so that nobody is signed out by the update. gen_random_uuid() is built into PostgreSQL and takes its bits from the
-- server's strong random source; two of them make 244 random bits. New sessions get 256 bits from the application (SessionStore.CreateAsync).
alter table sessions add column form_token text;
update sessions set form_token = replace(gen_random_uuid()::text, '-', '') || replace(gen_random_uuid()::text, '-', '');
alter table sessions alter column form_token set not null;
