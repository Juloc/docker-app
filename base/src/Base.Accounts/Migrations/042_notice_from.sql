-- A notification about another app (decision 1092): the id its icon door knows and the app's name, so the bell, the desk's panel and the toast show whose message it is. Null: the app's own message, as every row until now.
alter table notifications add column icon_app text;
alter table notifications add column from_name text;
