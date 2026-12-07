-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- What runs comes from the filter, from memory: nothing to seed for those lists. The history is a table: 10 000 made-up lines, so the first page of /history is a cut of a long list.
insert into history (at, who_kind, who_id, action, stack, target, result)
select now() - make_interval(mins => n), 'person', $1::text, case n % 3 when 0 then 'container.stop' when 1 then 'container.start' else 'volume.delete' end, 'demo', 'demo-web-' || (n % 5), case when n % 7 = 0 then 'refused' else 'ok' end
from generate_series(1, 10000) n;
