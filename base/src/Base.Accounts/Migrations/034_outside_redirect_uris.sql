-- The return addresses of the client file an administrator dropped (the "redirect_uris" of Google's client JSON): the guide page warns when they do not hold this app's callback.
-- Null = unknown (a client entered by hand has no file); an empty list = a file with none.
alter table outside_clients add column redirect_uris text[];
