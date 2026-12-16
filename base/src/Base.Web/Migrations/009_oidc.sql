-- The outside sign-in (AUTH-19): the sign-ins that are under way (state, nonce and PKCE verifier of each, valid for ten minutes, used once; the verifier is stored encrypted)
-- and the logout tokens already seen (a token works once, and the entry goes when the token could no longer be accepted). Nothing here is a session or a key.
create table oidc_flows (
  id            uuid primary key,
  state_hash    text not null unique,
  browser_hash  text not null,
  nonce         text not null,
  verifier      text not null,
  redirect_uri  text not null,
  expires_at    timestamptz not null,
  back          text
);

create table oidc_logout_tokens (
  jti_hash    text primary key,
  expires_at  timestamptz not null
);
