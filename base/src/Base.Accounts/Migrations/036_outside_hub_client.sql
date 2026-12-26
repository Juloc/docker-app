-- One client of Google for many apps (decision 892, CONTRACT.md "One return address for the hub's Google client"): Google ends a grant for a CLIENT as a whole, so a revoke in one app would end the access of every app on the hub's client.
--   outside_accounts.hub_client   true for a connection made with the hub's client, set at save. Such a token is never queued for revoking by anything done in an app (disconnect, a refused grant, another account, a change or removal of the
--                                 client, a deleted person); only the hub's own order does that.
--   outside_is_hub_client         the same question for a client id: whether it is the id of the copy of the hub's client (provider '<name>-hub'). An app whose OWN client has that very id is on the same client at Google, so it counts too. A connection
--                                 with no client id (made before 035) was made with the app's own client, so that id is asked about.
--
-- Rows that exist already get FALSE, and that is right: until this version a connection with the hub's client could not be saved (the save looked for a row of the app's own client), so every connection here was made with an own client. The case of an
-- own client that IS the hub's is answered by the function at the moment it matters, not by the column.
--
-- The queue may still hold what that same fault put there: the grant of a refused save, waiting because Google did not answer. It is dropped where the app has no own client and holds the hub's, since sending it would end the access of every app.
-- Old queue rows carry no client, so this clean-up is a judgement by what is stored now; so is the client the rows that wait already are given (the provider's own client of now, else none).
--
--   outside_revoke_queue.client_id  the client the token was made with (the connection's, else the own client's id at that moment). The worker asks BEFORE it sends: a row on the hub's client is dropped unsent, also when no copy of the hub's client was
--                                   stored at the moment the row was queued (a deleted person, a hub that could not be reached). A row without one counts as the own client's.
--   outside_revoke_queue.by_hub     true for the hub's own order alone: that token IS sent.
alter table outside_accounts add column hub_client boolean not null default false;
alter table outside_revoke_queue add column client_id text, add column by_hub boolean not null default false;
update outside_revoke_queue q set client_id = (select o.client_id from outside_clients o where o.provider = q.provider);

delete from outside_revoke_queue q
  where exists (select 1 from outside_clients h where h.provider = q.provider || '-hub') and not exists (select 1 from outside_clients o where o.provider = q.provider);

create function outside_is_hub_client(p_provider text, p_client text) returns boolean language sql stable as $$
  select exists (select 1 from outside_clients h where h.provider = p_provider || '-hub' and h.client_id = coalesce(p_client, (select o.client_id from outside_clients o where o.provider = p_provider)))
$$;

create or replace function outside_person_deleted() returns trigger language plpgsql as $$
begin
  insert into outside_revoke_queue (user_id, provider, token_sealed, purpose, account_label, client_id)
  select user_id, provider, coalesce(refresh_sealed, access_sealed), case when refresh_sealed is not null then 'refresh' else 'access' end, account_label,
         coalesce(client_id, (select o.client_id from outside_clients o where o.provider = a.provider))
    from outside_accounts a where user_id = old.id and coalesce(refresh_sealed, access_sealed) is not null and not (hub_client or outside_is_hub_client(provider, client_id));
  return old;
end $$;
