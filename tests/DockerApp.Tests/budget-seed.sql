-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- Made-up data only (SEC-06). Every list of the app should have 10 000 rows here, so a page that asks in a loop or draws everything is red.
-- The app replaces this file together with its example feature.
insert into sk_items (id, user_id, title, note, done, created_at)
select gen_random_uuid(), $1, 'Item ' || g || ' & more', 'Note ' || g, g % 3 = 0, now() - g * interval '1 minute'
from generate_series(1, 10000) g;
