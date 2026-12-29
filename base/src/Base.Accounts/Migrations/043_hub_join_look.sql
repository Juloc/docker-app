-- The settings the hub sent with a sign-in that still waits for a question (decision 1138), so they are not lost on the way (hub_joins, 039). The values a person keeps lie in hub_settings (web/016).
alter table hub_joins add column look jsonb;
