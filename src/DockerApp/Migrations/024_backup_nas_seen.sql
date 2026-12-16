-- docker app, decision 188 (addendum 3, review): what a run saw of the NAS. `seen_host_key` is the key the NAS app named when it differed from the pinned one (the page shows both and a person may accept the new one); `last_free` is the free room a run saw on the target (bytes), so the page can show it without waking the NAS.
alter table backup_targets add column seen_host_key text check (seen_host_key is null or length(seen_host_key) between 1 and 120);
alter table backup_targets add column last_free bigint check (last_free is null or last_free >= 0);
