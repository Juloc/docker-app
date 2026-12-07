-- docker app, decision 78: the messages to people go through the base's outbox (hub_messages, CONTRACT-04), so the app's own outbox of slice 7 (006_events.sql) is not used any more. Messages that still waited in it were never sent
-- (no sender was connected) and are at most a day old by the rules of the old outbox; they are not carried over.
drop table outbox;
