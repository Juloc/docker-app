-- A flow that began silently (decision 758): the hub was asked with prompt=none, and its answer login_required (or one of the three like it) is no failure: the person is shown the sign-in page without an error text.
alter table hub_flows add column silent boolean not null default false;
