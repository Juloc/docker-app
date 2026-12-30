-- Several accounts on one browser (decision 1156): a session that is kept aside answers no request. The value is the mark of the browser that keeps it (no secret); null is an ordinary session.
alter table sessions add column parked text;
