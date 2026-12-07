-- Connect, a reconnect keeps the key (CONTRACT-03, decision 369): the asking app may say at the start that it wants a NEW key (newKey=1); without it a reconnect of an origin that holds a live key keeps that key and only adds rights.
-- The start and the exchange are two requests, so the word travels with the one-time code: new_key says whether redeeming this code may rotate the key of an origin that already has a live one.
-- Codes that were issued before this script (they live a minute) get false: they keep the key, which is the new default.
alter table connect_codes add column new_key boolean not null default false;
