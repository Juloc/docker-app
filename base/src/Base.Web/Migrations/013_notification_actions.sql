-- The buttons of a notification (decision 949): at most two, [{"text":..,"path":..,"kind":"primary"|"outline","icon":..}], only the app's own (never of another app). Null: none, as every row before.
-- They go when the person answers, and with the row when its key is replaced. The table is the accounts' (019_notifications.sql).
alter table notifications add column actions jsonb check (actions is null or (jsonb_typeof(actions) = 'array' and jsonb_array_length(actions) between 1 and 2));
