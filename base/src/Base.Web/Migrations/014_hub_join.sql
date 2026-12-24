-- A flow that a signed-in person began from their settings ("Connect"): only that account may be joined by what comes back.
alter table hub_flows add column join_user uuid;
