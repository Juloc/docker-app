-- Connect, the id the asking app gives itself (tool door, 1.3, TOOL-02, SEC-07): the hub's statement for a tool call names the caller by its id at the hub (azp), and this app compares that id with the one the connected app
-- gave when it asked (client_id on the connect request, an optional field). It is only the app's claim, shown on the consent page and kept with the key; it never opens anything by itself (the key does, and the person allowed this app).
-- A connected app that gave none (null) cannot use the hub's statement: the statement path of the tool door fails closed for it.
alter table connect_codes add column client_id text;
alter table connected_apps add column client_id text;
