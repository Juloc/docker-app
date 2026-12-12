-- The auth secret of a push subscription is sealed (decision 449, found by the JulOS thread on 10 December): whoever reads the database (a backup, a dump) could otherwise, with the endpoint and the
-- p256dh key beside it, send pushes in the app's name to that device (RFC 8291 needs the auth secret to encrypt a message the browser accepts). auth_sealed holds it sealed with the secret key
-- (SecretBox, bound to the row's id); the old plain column stays nullable until the start of the app has sealed every row (PushStore.SealOldAsync), and every row has exactly one of the two.
alter table push_subscriptions add column auth_sealed bytea;
alter table push_subscriptions alter column auth drop not null;
alter table push_subscriptions add constraint push_subscriptions_auth_one check ((auth is null) <> (auth_sealed is null));
