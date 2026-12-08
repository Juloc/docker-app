-- Connect, extras of the request (decision 405, CONTRACT-03): a granter may declare extra parameters of the connect request (the hub's sign-in addresses and roles). They are checked at the consent page, shown to the person,
-- and kept with the one-time code as one JSON object of the canonical values, so the exchange (a request of its own) gives them to the granter's hook inside its transaction. Null: none. Never a secret in it.
alter table connect_codes add column extras jsonb;
