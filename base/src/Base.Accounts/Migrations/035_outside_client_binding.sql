-- A client is bound to what was made with it (decision 857).
--   outside_clients.link   the link a copy of the HUB's client (provider '<name>-hub') was fetched through: the SHA-256 of the app key and the hub's address. A copy whose link is not the current one (another hub, another key) is not used and is dropped. Null for the installation's own client.
--   outside_flows.client_id    the id of the client the authorize step used: the finish compares it with the client now in use, so a code that was made for another client is never exchanged with this one's secret.
--   outside_accounts.client_id the id of the client the connection was made with (null = unknown, a connection of before): a refresh under another client's id is not tried, the connection goes to needs_reconnect.
alter table outside_clients add column link text;
alter table outside_flows add column client_id text;
alter table outside_accounts add column client_id text;
