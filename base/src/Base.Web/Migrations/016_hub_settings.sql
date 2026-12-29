-- "Set once at the hub, valid everywhere" (decision 1138): what the hub sent for a person who came through it, kept APART from what the person set here.
--   hub_settings     one value per person and key, only lang, scheme, accent, density and zone, each checked by the rule of the key. Keyed like the account link: the hub's address and the person's sub there
--   person_settings  what counts for a person: their own value, else what the hub sent (only while the account is joined to that hub and the app is connected to it)
create table hub_settings (
  issuer      text not null,
  sub         text not null,
  user_id     uuid not null references users (id) on delete cascade,
  key         text not null check (key in ('lang', 'scheme', 'accent', 'density', 'zone')),
  value       jsonb not null,
  updated_at  timestamptz not null default now(),
  primary key (issuer, sub, key)
);
create index hub_settings_user_idx on hub_settings (user_id);

create view person_settings as
  select s.user_id, s.key, s.value from user_settings s
  union all
  select h.user_id, h.key, h.value from hub_settings h join users u on u.id = h.user_id
  where u.hub_sub = h.sub and h.issuer = (select i.value #>> '{}' from instance_settings i where i.key = 'hub.url')
    and not exists (select 1 from user_settings o where o.user_id = h.user_id and o.key = h.key);

-- The page "Appearance" stored the app's default as the person's own value as soon as anything on it was saved. For people of the hub such a value is no choice; it would stand over what the hub sends, so it goes. What counts
-- for them stays the same until the hub sends something; a real choice (a language, light, a colour) stays theirs.
delete from user_settings s using users u
  where u.id = s.user_id and u.hub_sub is not null
    and (s.key, s.value #>> '{}') in (('lang', 'system'), ('scheme', 'auto'), ('density', 'app'), ('zone', 'device'));
