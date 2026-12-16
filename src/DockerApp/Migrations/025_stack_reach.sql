-- docker app, decision 190: how an installed app is reached (home or internet), kept per stack so no later route PUT is undone by the catalog's entry. Null: the entry's reach.
alter table stacks add column reach text check (reach is null or reach in ('home', 'internet'));
