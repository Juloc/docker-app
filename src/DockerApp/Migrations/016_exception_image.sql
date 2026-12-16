-- docker app (docs/DECISIONS.md 180): an exception belongs to the image it was given for. Each row names the repository (no tag, no digest) of the service it was given for; a new tag or digest of the same repository keeps it, another repository does not.
alter table stack_exceptions add column image text check (image is null or length(image) between 1 and 300);

-- what was granted before this column: the repositories of the images in the stack's current version. A grant is not tied to a service in the table, so a stack with several images gets one row of the same grant for each repository
-- (what the stack could do before stays what it can do, never more). A stack without a current version or without an image line keeps the row without an image: it covers nothing until a person grants it again.
create temporary table exception_repos as
  select distinct e.id, regexp_replace(regexp_replace(m.g[1], '@.*$', ''), ':[^/:]*$', '') as repo
  from stack_exceptions e
  join stacks s on s.name = e.stack
  join stack_versions v on v.stack_id = s.id and v.version = s.current_version
  cross join lateral regexp_matches(v.compose, '^[ \t-]*image:[ \t]*["'']?([^ \t"''#\r\n]+)', 'gn') as m(g)
  where length(m.g[1]) > 0 and m.g[1] !~ '[^A-Za-z0-9._:/@+-]';

drop index stack_exceptions_one;
-- the grant is unique for its image, too
create unique index stack_exceptions_one on stack_exceptions (stack, kind, value, coalesce(target, ''), read_only, below, coalesce(image, ''));

-- the first repository of each grant goes into the row itself, the further ones become rows of their own
update stack_exceptions e set image = r.repo
  from (select distinct on (id) id, repo from exception_repos order by id, repo) r where r.id = e.id;
insert into stack_exceptions (id, stack, kind, value, target, read_only, below, granted_by, granted_at, note, image)
  select gen_random_uuid(), e.stack, e.kind, e.value, e.target, e.read_only, e.below, e.granted_by, e.granted_at, e.note, r.repo
  from exception_repos r join stack_exceptions e on e.id = r.id and e.image is distinct from r.repo;


drop table exception_repos;
