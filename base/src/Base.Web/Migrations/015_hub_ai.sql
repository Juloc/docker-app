-- Whether the hub itself answers AI calls with its key (hub.ai, decision 1059): only a key typed by hand, or a connect that granted "ai" without naming an address of the AI, does. A hub linked for the sign-in or messages is no AI.
insert into instance_settings (key, value)
select 'hub.ai', 'true'::jsonb
where exists (select 1 from instance_settings where key = 'hub.app_key')
  and (not exists (select 1 from app_connections where kind = 'hub') or exists (select 1 from app_connections where kind = 'hub' and 'ai' = any(scopes) and ai_base is null))
on conflict (key) do nothing;
