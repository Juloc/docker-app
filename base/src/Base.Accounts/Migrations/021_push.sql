-- Phone push (Web Push, 2.0 slice 12, decision 403, SHELL-05): every app can push a notification to the phones of the person it is for.
--   push_vapid          the key pair of the app (VAPID, RFC 8292), exactly one row, made the first time someone switches push on. The private half is sealed with the secret key
--                       (SecretBox, AES-256-GCM; the key is not in the database), never in an answer or a log; the public half goes to the browser. If the pair were replaced, every device
--                       would have to switch push on again; there is no button for it.
--   push_subscriptions  one row per device and browser of a person: the endpoint at the browser's push service and the two keys of the browser (p256dh, auth). The endpoint is unique
--                       across ALL people (a subscription belongs to one person); a dead one (the push service says 404 or 410) is deleted. Every statement that reads or deletes one names the
--                       person (DATA-03); a deleted person takes them with them (AUTH-12).
create table push_vapid (
  id              boolean primary key default true check (id),
  public_key      bytea not null check (octet_length(public_key) = 65),
  private_sealed  bytea not null,
  created_at      timestamptz not null default now()
);

create table push_subscriptions (
  id          uuid primary key default gen_random_uuid(),
  user_id     uuid not null references users (id) on delete cascade,
  endpoint    text not null unique check (char_length(endpoint) <= 1000),
  p256dh      bytea not null check (octet_length(p256dh) = 65),
  auth        bytea not null check (octet_length(auth) = 16),
  label       text not null check (char_length(label) between 1 and 60),
  created_at  timestamptz not null default now(),
  last_ok     timestamptz
);
create index push_subscriptions_user_idx on push_subscriptions (user_id, created_at);
