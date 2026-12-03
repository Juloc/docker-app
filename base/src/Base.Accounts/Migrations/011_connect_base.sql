-- Connect, the address of this app the grant named (tool door, 1.3, SEC-07, TOOL-03, decision 352): the audience (aud) of the hub's statement for a tool call must be THIS app, and what this app is called
-- must not come from the request that carries the statement (a Host header can be written by whoever reaches the app). At connect the granter's own address is already in connect_codes.base_url (the iss that went back
-- to the asking app, in the one form of an origin); redeeming the code now keeps it with the connected app. The statement check compares aud with it. A connected app without one (connected before this
-- migration) cannot use a statement until it connects again: the statement path fails closed for it.
alter table connected_apps add column base_url text;
