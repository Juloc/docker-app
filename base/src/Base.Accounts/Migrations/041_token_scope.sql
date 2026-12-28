-- The scope of an access token (decision 1088): which door the key opens, and only that one. 'tools' is the tool door, so every key that is already there stays exactly what it was; an app declares its own scopes (BaseAppOptions.TokenScopes).
alter table access_tokens add column scope text not null default 'tools';
