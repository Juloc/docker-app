-- A sign-in at the hub that only confirms the person of a session (AUTH-15): whose session asked, and where the page goes back to afterwards.
alter table hub_flows add column confirm_user uuid;
alter table hub_flows add column confirm_session uuid;
alter table hub_flows add column back text;
alter table hub_flows add column purpose text;
