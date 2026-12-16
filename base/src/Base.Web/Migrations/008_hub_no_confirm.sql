-- A sign-in at the hub never only confirms the person of a session any more (AUTH-15, decision 762): the flow no longer knows whose session asked or what for. Flows live ten minutes, so nothing is lost.
alter table hub_flows drop column confirm_user;
alter table hub_flows drop column confirm_session;
alter table hub_flows drop column purpose;
