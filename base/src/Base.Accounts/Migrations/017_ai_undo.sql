-- The undo of an AI call belongs to the AI change, not to the history (audit of 6 December 2026, finding 10, decision 383).
-- The mark "undone" was a history line (tool.undo) that the general trim of the history deletes, so after enough other events the Undo button came back and the undo could run twice.
-- undone_at  set by the one press of Undo that claimed the call, inside the transaction of the undo itself; null: not undone. A call is undone as a whole: every change of the call gets the mark.
-- Old undos stay undone: the changes of a call that has a tool.undo line (detail "of=<call_line> ...", the same person) get the time of that line.
alter table ai_changes add column undone_at timestamptz;
update ai_changes c set undone_at = u.at
from account_audit u
where u.event = 'tool.undo' and u.user_id = c.user_id and u.detail like 'of=' || c.call_line || ' %';
