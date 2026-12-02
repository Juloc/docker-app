-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- The docker app has no table of its own that a list reads: what runs comes from the filter, from memory. Nothing to seed.
select $1::uuid;
