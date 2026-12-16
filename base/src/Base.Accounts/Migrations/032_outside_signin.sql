-- Sign-in through any OpenID Connect provider (AUTH-19): a person is found by (issuer, sub) in columns of their own, never by name or e-mail.
-- entitlements (a list of words) and quotas (a map of numbers) are what the provider says about the person; an app reads them through the Caller and nothing else uses them.
alter table users add column oidc_issuer text;
alter table users add column oidc_sub text;
alter table users add column entitlements jsonb;
alter table users add column quotas jsonb;
alter table users add constraint users_oidc_both check ((oidc_issuer is null) = (oidc_sub is null));
create unique index users_oidc_key on users (oidc_issuer, oidc_sub) where oidc_sub is not null;

-- "outside": the person has no password and no authenticator here, they come in through the hub or through the outside provider. One column, so every statement that asked "hub_sub is not null" for this asks the same question.
alter table users add column outside boolean generated always as (hub_sub is not null or oidc_sub is not null) stored;

-- the provider's session id and the ID token (the hint for its end-session) stay on the session row only
alter table sessions add column oidc_sid text;
alter table sessions add column oidc_hint text;
