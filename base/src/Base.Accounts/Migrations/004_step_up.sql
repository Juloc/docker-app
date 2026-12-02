-- "Confirm it is you" (AUTH-15): when the person behind a session last proved who they are (the password, a code of the authenticator, a sign-in with both,
-- or a fresh sign-in at the hub). An app's dangerous step needs a proof of the last few minutes; nothing else is kept.
alter table sessions add column confirmed_at timestamptz;
