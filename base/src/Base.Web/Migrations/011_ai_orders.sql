-- Large AI jobs (AI-01): an order is a number of calls a person started on purpose, counted here and not against the daily limit (ai_calls). An admin allows the largest one (ai.order_calls, 0: off).
-- No prompt, no answer and no content of any kind: only who, what for (the app's short purpose key), how many calls, how many were used and until when.
--   state       running (takes calls until expires_at), done (the app had all it wanted, or a new order replaced an expired one), stopped (the person)
--   resume_at   the AI's budget was used up, or the AI is away: no further call of the order goes to the hub before this time
create table ai_orders (
  id          uuid primary key,
  user_id     uuid not null references users (id) on delete cascade,
  purpose     text not null check (char_length(purpose) between 1 and 40),
  calls       int not null check (calls >= 1),
  used        int not null default 0 check (used >= 0 and used <= calls),
  state       text not null default 'running' check (state in ('running', 'done', 'stopped')),
  resume_at   timestamptz,
  created_at  timestamptz not null,
  expires_at  timestamptz not null
);
-- a person has at most one running order; the index also makes two starts at the same moment give one
create unique index ai_orders_running on ai_orders (user_id) where state = 'running';
create index ai_orders_user on ai_orders (user_id);
create index ai_orders_end on ai_orders (expires_at);
