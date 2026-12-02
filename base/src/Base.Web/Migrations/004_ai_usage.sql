-- The AI through the hub (AI-01): what each person asked, counted per day BEFORE the call, so a person's daily limit and the cap for everybody hold.
-- The table is called ai_calls, not ai_usage: an app that had its own AI client (calendar, its migration 008) already has a table ai_usage.
create table ai_calls (
  user_id  uuid not null references users (id) on delete cascade,
  day      date not null,
  calls    int not null default 0,
  primary key (user_id, day)
);
create index ai_calls_day on ai_calls (day);

-- The pseudonym a person has towards the hub (the header X-AI-Person, only while the setting ai.person_header is on): a random value made here,
-- stable per person and app, never the id, a name or a token. It goes with the person.
create table ai_people (
  user_id     uuid primary key references users (id) on delete cascade,
  pseudonym   text not null unique,
  created_at  timestamptz not null default now()
);

-- The key store of the hub (HubKeyStore) has neutral names, because the hub app key will carry more scopes than the AI. Calendar's own client kept
-- the address and the key under ai.*, encrypted with the same owner id: they move over, so calendar keeps its key when it switches to the base's client.
update instance_settings set key = 'hub.api_url' where key = 'ai.hub_url' and not exists (select 1 from instance_settings where key = 'hub.api_url');
update instance_settings set key = 'hub.app_key' where key = 'ai.hub_key' and not exists (select 1 from instance_settings where key = 'hub.app_key');
