-- Connect, rights the granter cannot give now (decision 1057, CONTRACT-03): the rights asked for that the consent page had to leave out, as "scope:code", kept with the one-time code so the exchange names them. Null: none.
alter table connect_codes add column missing text[];
