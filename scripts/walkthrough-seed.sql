-- Rows for the walkthrough (tools/walkthrough.sh): run once in its throwaway database, after the test account exists.
-- Made-up data only (SEC-06). What runs comes from Docker (the stacks table holds only what was taken over, nothing yet), which the walkthrough does not start (dev/demo.sh does, with a fake one), so the pages are walked in its "Docker does not answer" state.
-- Three more people for the people pages: one active, one blocked, one invited who has no link any more (a link is a secret nobody can write into a file). Made-up names, no password and no key that anybody could use.
insert into users (id, name, password_hash, totp_secret, totp_confirmed, roles, state) values
  ('00000000-0000-7000-8000-0000000000a1', 'ines', '', '', true, array['member'], 'active'),
  ('00000000-0000-7000-8000-0000000000a2', 'noor', '', '', true, array['viewer'], 'blocked'),
  ('00000000-0000-7000-8000-0000000000a3', 'omar', '', '', false, array['member'], 'invited');

-- Two connected apps for the list of connected apps (CONTRACT-03; the page exists only when the start app runs with --connect-demo): one live, one taken back. Made-up names and addresses; the key hashes are filler no key hashes to.
insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, linked_at, revoked_at) values
  ('00000000-0000-7000-8000-0000000000c1', 'https://calendar.example', 'Calendar', 'https://calendar.example/connect/return', array['demo.read'], 'seed-filler-hash-not-a-key-1', now() - interval '3 days', null),
  ('00000000-0000-7000-8000-0000000000c2', 'https://notes.example', 'Notes', 'https://notes.example/connect/return', array['demo.read'], null, now() - interval '9 days', now() - interval '2 days');

-- What this app is connected to (CONTRACT-03, the asking half; the page /settings/connect): the hub (with the sign-in client and the AI connection its connect made) and another app. Made-up names and addresses; no key (the hub's key is the hub's setting).
insert into app_connections (id, origin, kind, name, base_url, key_sealed, scopes, app_id, signin_issuer, ai_base, linked_at) values
  ('00000000-0000-7000-8000-0000000000d1', 'https://hub.example', 'hub', 'hub.example', 'https://hub.example', null, array['ai', 'signin'], 'app-seed-1', 'https://hub.example', 'https://ai.example', now() - interval '2 days'),
  ('00000000-0000-7000-8000-0000000000d2', 'https://notes.example', 'app', 'notes.example', 'https://notes.example', null, array['notes.read'], 'app-seed-2', null, null, now() - interval '5 hours'),
  ('00000000-0000-7000-8000-0000000000d3', 'https://nas.example', 'app', 'nas.example', 'https://nas.example', null, array['nas.backup', 'nas.wake', 'nas.status'], 'app-seed-3', null, null, now() - interval '1 hour');

-- The machine backup's targets (/backup): a folder on this machine and the NAS (made-up address and key; its last night could not wake it).
-- The folder is the one dev/demo.sh makes, so a backup of the made-up machine ends good there (flows/machine-backup.flow); the path is not shown.
insert into backup_targets (id, kind, name, path, enabled, host, port, user_name, host_key, source, last_code) values
  ('00000000-0000-7000-8000-0000000000e1', 'folder', 'Second disk', '/tmp/docker-app-demo-disk', true, null, null, null, null, 'own', null),
  ('00000000-0000-7000-8000-0000000000e2', 'sftp', 'NAS', '/app-backup', true, '192.0.2.20', 22, 'app-backup', 'ssh-ed25519 SHA256:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU', 'nas', 'nas_quiet_hours');

-- The history (slice 3a, /history): a copy that can still be put back, one that has expired, and lines of a person, an AI, a failure, an action that is still running and one of the update window. Made-up names and paths.
insert into copies (id, kind, target, path, size_bytes, sha256, created_at, expires_at, removed_at) values
  ('00000000-0000-7000-8000-0000000000e1', 'volume', 'demo_cache', '/backup/vol-demo_cache-20261206-101500-0000000e.tar.gz', 52428800, repeat('a', 64), now() - interval '1 day', now() + interval '6 days', null),
  ('00000000-0000-7000-8000-0000000000e2', 'volume', 'old_scratch', '/backup/vol-old_scratch-20261120-090000-0000000f.tar.gz', 1048576, repeat('b', 64), now() - interval '17 days', now() - interval '10 days', now() - interval '10 days');
insert into history (at, who_kind, who_id, chat, action, stack, target, result, copy_id, undo_state) values
  (now() - interval '1 day', 'person', 'ines', null, 'volume.delete', 'demo', 'demo_cache', 'ok', '00000000-0000-7000-8000-0000000000e1', 'available'),
  (now() - interval '17 days', 'ai', 'assistant', 'cleanup of old data', 'volume.delete', null, 'old_scratch', 'ok', '00000000-0000-7000-8000-0000000000e2', 'expired'),
  (now() - interval '3 hours', 'person', 'ines', null, 'container.remove', 'shop', 'shop-api-1', 'container_running', null, null),
  (now() - interval '2 hours', 'person', 'noor', null, 'container.restart', 'demo', 'demo-web-1', 'ok', null, null),
  (now() - interval '5 hours', 'window', '', null, 'stack.update', 'demo', 'demo', 'running', null, null),
  (now() - interval '1 hour', 'window', '', null, 'container.start', 'demo', 'demo-db-1', 'ok', null, null);

-- exceptions per stack (slice 3c): two made-up exceptions of the stack demo, so its tab is walked with rows
insert into stack_exceptions (id, stack, kind, value, target, read_only, below, granted_by, granted_at, note) values
  ('00000000-0000-7000-8000-0000000000f1', 'demo', 'bind_mount', '/srv/demo/data', '/data', false, false, 'ines', now() - interval '2 days', 'the data of the demo stack'),
  ('00000000-0000-7000-8000-0000000000f2', 'demo', 'cap_add', 'NET_ADMIN', null, false, false, 'ines', now() - interval '1 day', '');

-- editing and versions (slice 4): the stack demo with three versions of a made-up file (the third runs), so the edit page, the versions tab, a version and the question that puts one back are walked with rows in them. The settings stay empty (sealed ones need the app's key).
insert into stacks (id, name, kind, current_version) values ('00000000-0000-7000-8000-0000000000e1', 'demo', 'family', null);
insert into stack_versions (id, stack_id, version, compose, note, author_kind, author_id, created_at) values
  ('00000000-0000-7000-8000-0000000000e2', '00000000-0000-7000-8000-0000000000e1', 1, E'services:\n  web:\n    image: registry.example.com/demo/web:1.0\n', 'taken over', 'adopt', '', now() - interval '9 days'),
  ('00000000-0000-7000-8000-0000000000e3', '00000000-0000-7000-8000-0000000000e1', 2, E'services:\n  web:\n    image: registry.example.com/demo/web:1.1\n    ports:\n      - "8080:8080"\n', 'update', 'window', '', now() - interval '3 days'),
  ('00000000-0000-7000-8000-0000000000e4', '00000000-0000-7000-8000-0000000000e1', 3, E'services:\n  web:\n    image: registry.example.com/demo/web:1.1\n    restart: unless-stopped\n    ports:\n      - "127.0.0.1:8080:8080"\n    environment:\n      MODE: fast\n      DB_PASSWORD: "made-up"\n    healthcheck:\n      interval: 30s\n  db:\n    image: postgres:18\n    environment:\n      - POSTGRES_USER=demo\n', 'port only inside', 'person', 'ines', now() - interval '1 day');
update stacks set current_version = 3 where id = '00000000-0000-7000-8000-0000000000e1';

-- updates (slice 6): a failed update of the stack demo, held for three days by the window, so the page's failure marks have a row
insert into update_failures (stack, target, result, failed_at) values ('demo', 'registry.example.com/demo/web:1.2', 'rolled_back', now() - interval '1 day');

-- events (slice 7): two open events of Docker (a crash that came three times, an out-of-memory kill), one that was marked as seen, so "needs a look", the history and the settings page have rows
insert into history (at, who_kind, who_id, action, stack, target, result, times, seen_at, seen_by) values
  (now() - interval '20 minutes', 'docker', '', 'event.crash', 'demo', 'demo-web-1', 'crashed', 3, null, null),
  (now() - interval '2 hours', 'docker', '', 'event.oom', 'demo', 'demo-db-1', 'oom', 1, null, null),
  (now() - interval '1 day', 'docker', '', 'event.unhealthy', 'demo', 'demo-web-1', 'unhealthy', 1, now() - interval '20 hours', 'ines');

-- schedules (decision 91): six made-up schedules (one paused, one whose last runs failed) with their last runs, so the list, a schedule's page and its forms are walked with rows. The runs lie at the times the schedules name (in UTC, the
-- installation's zone until a person sets another), computed from now, so the pictures read right on any day; the next runs lie ahead, so the clock runs none of them.
create function pg_temp.run_at(freq text, wd int, md int, h int, m int, back boolean, skip int default 0) returns timestamptz language sql as $$
  select ts from (
    select (date_trunc('day', now() at time zone 'UTC') + g * interval '1 day' + make_time(h, m, 0)) at time zone 'UTC' as ts from generate_series(-70, 70) g
  ) x
  where (freq = 'daily' or (freq = 'weekly' and extract(dow from ts at time zone 'UTC') = wd) or (freq = 'monthly' and extract(day from ts at time zone 'UTC') = md))
    and (case when back then ts <= now() else ts > now() end)
  order by case when back then ts end desc, case when not back then ts end asc
  offset skip limit 1
$$;
insert into schedules (id, name, kind, target, freq, weekday, month_day, hour, minute, paused, created_by, next_run_at, next_zone) values
  ('00000000-0000-7000-8000-0000000000a1', 'Sonntags aufräumen', 'cleanup_images', null, 'weekly', 0, null, 3, 0, false, 'ines', pg_temp.run_at('weekly', 0, null, 3, 0, false), 'UTC'),
  ('00000000-0000-7000-8000-0000000000a2', 'Nach Updates suchen', 'check_updates', null, 'daily', null, null, 6, 0, false, 'ines', pg_temp.run_at('daily', null, null, 6, 0, false), 'UTC'),
  ('00000000-0000-7000-8000-0000000000a3', 'Stack demo neu starten', 'restart_stack', 'demo', 'weekly', 1, null, 4, 0, false, 'noor', pg_temp.run_at('weekly', 1, null, 4, 0, false), 'UTC'),
  ('00000000-0000-7000-8000-0000000000a4', 'Datenbank-Container starten', 'restart_container', 'demo-db-1', 'daily', null, null, 1, 0, false, 'noor', pg_temp.run_at('daily', null, null, 1, 0, false), 'UTC'),
  ('00000000-0000-7000-8000-0000000000a5', 'Update für Stack demo', 'update_stack', 'demo', 'weekly', 3, null, 3, 30, true, 'ines', null, null),
  ('00000000-0000-7000-8000-0000000000a6', 'Monatsanfang aufräumen', 'cleanup_images', null, 'monthly', null, 1, 5, 0, false, 'ines', pg_temp.run_at('monthly', null, 1, 5, 0, false), 'UTC');
insert into schedule_runs (schedule_id, started_at, finished_at, result, by_hand, freed) values
  ('00000000-0000-7000-8000-0000000000a1', pg_temp.run_at('weekly', 0, null, 3, 0, true), pg_temp.run_at('weekly', 0, null, 3, 0, true) + interval '12 seconds', 'ok', false, 22548578304),
  ('00000000-0000-7000-8000-0000000000a1', pg_temp.run_at('weekly', 0, null, 3, 0, true, 1), pg_temp.run_at('weekly', 0, null, 3, 0, true, 1) + interval '9 seconds', 'ok', false, 1073741824),
  ('00000000-0000-7000-8000-0000000000a2', pg_temp.run_at('daily', null, null, 6, 0, true), pg_temp.run_at('daily', null, null, 6, 0, true) + interval '4 seconds', 'ok', false, null),
  ('00000000-0000-7000-8000-0000000000a2', pg_temp.run_at('daily', null, null, 6, 0, true, 1), pg_temp.run_at('daily', null, null, 6, 0, true, 1) + interval '5 seconds', 'ok', false, null),
  ('00000000-0000-7000-8000-0000000000a2', pg_temp.run_at('daily', null, null, 6, 0, true, 2) + interval '2 hours', pg_temp.run_at('daily', null, null, 6, 0, true, 2) + interval '2 hours 4 seconds', 'ok', true, null),
  ('00000000-0000-7000-8000-0000000000a3', pg_temp.run_at('weekly', 1, null, 4, 0, true), pg_temp.run_at('weekly', 1, null, 4, 0, true) + interval '8 seconds', 'ok', false, null),
  ('00000000-0000-7000-8000-0000000000a4', pg_temp.run_at('daily', null, null, 1, 0, true), pg_temp.run_at('daily', null, null, 1, 0, true) + interval '1 second', 'not_running', false, null),
  ('00000000-0000-7000-8000-0000000000a4', pg_temp.run_at('daily', null, null, 1, 0, true, 1), pg_temp.run_at('daily', null, null, 1, 0, true, 1) + interval '1 second', 'not_running', false, null),
  ('00000000-0000-7000-8000-0000000000a6', pg_temp.run_at('monthly', null, 1, 5, 0, true), pg_temp.run_at('monthly', null, 1, 5, 0, true) + interval '14 seconds', 'ok', false, 3221225472);

-- The restore pages (decision 203): two more kept stacks, three good sets with the list of their apps (what a run keeps for the page), and two restores of the job page (one running, one done with a way back).
insert into stacks (id, name, kind, current_version) values
  ('00000000-0000-7000-8000-0000000000f1', 'wiki', 'family', null),
  ('00000000-0000-7000-8000-0000000000f2', 'paperless', 'family', null);
insert into stack_versions (id, stack_id, version, compose, note, author_kind, author_id, created_at) values
  ('00000000-0000-7000-8000-0000000000f3', '00000000-0000-7000-8000-0000000000f1', 1, E'services:\n  web:\n    image: registry.example.com/wiki/web:1.0\n', 'taken over', 'adopt', '', now() - interval '9 days'),
  ('00000000-0000-7000-8000-0000000000f4', '00000000-0000-7000-8000-0000000000f2', 1, E'services:\n  web:\n    image: registry.example.com/paperless/web:1.0\n', 'taken over', 'adopt', '', now() - interval '9 days');
update stacks set current_version = 1 where id in ('00000000-0000-7000-8000-0000000000f1', '00000000-0000-7000-8000-0000000000f2');
insert into backup_runs (id, set_name, kind, started_at, finished_at, state, size_bytes, files, targets_ok, targets_bad, contents) values
  ('00000000-0000-7000-8000-0000000000f5', 'set-20261222-030000-daily', 'daily', now() - interval '6 hours', now() - interval '6 hours' + interval '4 minutes', 'ok', 5153960755, 8, 1, 0,
   '[{"k":"db_own","s":"demo","p":"db","z":314572800,"e":"postgres"},{"k":"volume","s":"demo","p":"demo_data","z":104857600},{"k":"db_own","s":"wiki","p":"db","z":52428800,"e":"postgres"},{"k":"volume","s":"wiki","p":"wiki_pages","z":209715200},{"k":"volume","s":"paperless","p":"paperless_media","z":1181116006},{"k":"db_own","s":"paperless","p":"db","z":104857600,"e":"postgres"},{"k":"db_own","s":"caddy","p":"db","z":1048576,"e":"postgres"},{"k":"volume","s":"gone","p":"gone_files","z":2097152}]'),
  ('00000000-0000-7000-8000-0000000000f6', 'set-20261221-030000-daily', 'daily', now() - interval '30 hours', now() - interval '30 hours' + interval '4 minutes', 'ok', 5046586573, 8, 1, 0, null),
  ('00000000-0000-7000-8000-0000000000f7', 'set-20261220-141200-manual', 'manual', now() - interval '2 days', now() - interval '2 days' + interval '4 minutes', 'ok', 4932501234, 8, 1, 0, null);
insert into job_runs (id, kind, title, subject, steps, state, outcome, last_seq, created_at, finished_at) overriding system value values
  (9001, 'machine-restore', 'Restore wiki from set-20261222-030000-daily', 'set-20261222-030000-daily wiki', '[{"key":"open","weight":1},{"key":"point","weight":3},{"key":"beside","weight":4},{"key":"swap","weight":4},{"key":"start","weight":3}]', 'running', null, 4, now() - interval '2 minutes', null),
  (9002, 'machine-restore', 'Restore wiki from set-20261222-030000-daily', 'set-20261222-030000-daily wiki', '[{"key":"open","weight":1},{"key":"point","weight":3},{"key":"beside","weight":4},{"key":"swap","weight":4},{"key":"start","weight":3}]', 'ok', 'ok', 11, now() - interval '9 minutes', now() - interval '4 minutes');
insert into job_run_events (job_id, seq, at, kind, step, step_state, outcome) values
  (9001, 1, now() - interval '2 minutes', 'step', 'open', 'running', null), (9001, 2, now() - interval '110 seconds', 'step', 'open', 'done', null),
  (9001, 3, now() - interval '100 seconds', 'step', 'point', 'running', null), (9001, 4, now() - interval '60 seconds', 'step', 'point', 'done', null),
  (9002, 1, now() - interval '9 minutes', 'step', 'open', 'running', null), (9002, 2, now() - interval '9 minutes', 'step', 'open', 'done', null),
  (9002, 3, now() - interval '8 minutes', 'step', 'point', 'running', null), (9002, 4, now() - interval '7 minutes', 'step', 'point', 'done', null),
  (9002, 5, now() - interval '7 minutes', 'step', 'beside', 'running', null), (9002, 6, now() - interval '6 minutes', 'step', 'beside', 'done', null),
  (9002, 7, now() - interval '6 minutes', 'step', 'swap', 'running', null), (9002, 8, now() - interval '5 minutes', 'step', 'swap', 'done', null),
  (9002, 9, now() - interval '5 minutes', 'step', 'start', 'running', null), (9002, 10, now() - interval '4 minutes', 'step', 'start', 'done', null),
  (9002, 11, now() - interval '4 minutes', 'end', null, null, 'ok');
-- the point the finished restore 9002 kept (its way back), so its page shows "Back to the old state"
insert into update_points (id, job, stack, version_before, version_after, created_at, expires_at) values
  ('00000000-0000-7000-8000-0000000000f8', 'restore-9002-wiki', 'wiki', 1, 1, now() - interval '8 minutes', now() + interval '7 days');

-- image recipes and builds (decision 208): one built (its image is the made-up demo:6), one being built from a repository, one that failed
insert into image_recipes (id, name, tag, source, url, branch, folder, dockerfile, place, created_by, created_kind, updated_by, updated_kind) values
  ('11111111-2222-3333-4444-555555555555', 'demo', '6', 'text', null, null, null, E'FROM debian:13-slim\n\nRUN apt-get update \\\n && apt-get install -y --no-install-recommends curl git\n\nCMD ["sleep", "infinity"]\n', 'machine', 'ines', 'person', 'ines', 'person'),
  ('11111111-2222-3333-4444-666666666666', 'backup-tools', '1.2', 'github', 'https://github.com/example/tools', 'main', 'backup-tools', null, 'machine', 'ines', 'person', 'ines', 'person'),
  ('11111111-2222-3333-4444-777777777777', 'wiki-export', 'latest', 'github', 'https://github.com/example/tools', 'main', 'wiki-export', null, 'machine', 'claude', 'ai', 'claude', 'ai');
insert into image_recipe_revisions (id, recipe_id, before, after, saved_at, saved_by, saved_kind) values
  ('11111111-2222-3333-4444-aaaaaaaaaaaa', '11111111-2222-3333-4444-555555555555', '{"Name":"demo","Tag":"6","Source":"text","Url":null,"Branch":null,"Folder":null,"Dockerfile":"FROM debian:13-slim\nRUN apt-get update\n","Place":"machine"}', '0000000000000000', now() - interval '3 days', 'claude', 'ai');
insert into job_runs (id, kind, title, subject, steps, state, outcome, last_seq, created_at, finished_at) overriding system value values
  (9003, 'image-build', 'Build demo:6', '11111111-2222-3333-4444-555555555555', '[{"key":"fetch","weight":1},{"key":"read","weight":1},{"key":"build","weight":10},{"key":"save","weight":1}]', 'ok', 'ok', 9, now() - interval '3 hours', now() - interval '3 hours' + interval '108 seconds'),
  (9004, 'image-build', 'Build backup-tools:1.2', '11111111-2222-3333-4444-666666666666', '[{"key":"fetch","weight":1},{"key":"read","weight":1},{"key":"build","weight":10},{"key":"save","weight":1}]', 'running', null, 6, now() - interval '40 seconds', null),
  (9005, 'image-build', 'Build wiki-export:latest', '11111111-2222-3333-4444-777777777777', '[{"key":"fetch","weight":1},{"key":"read","weight":1},{"key":"build","weight":10},{"key":"save","weight":1}]', 'failed', 'ib_build_failed', 7, now() - interval '1 day', now() - interval '1 day' + interval '2 minutes');
insert into job_run_events (job_id, seq, at, kind, step, step_state, outcome) values
  (9003, 1, now() - interval '3 hours', 'step', 'fetch', 'running', null), (9003, 2, now() - interval '3 hours', 'step', 'fetch', 'done', null), (9003, 3, now() - interval '3 hours', 'step', 'read', 'running', null),
  (9003, 4, now() - interval '3 hours', 'step', 'read', 'done', null), (9003, 5, now() - interval '3 hours', 'step', 'build', 'running', null), (9003, 6, now() - interval '3 hours', 'step', 'build', 'done', null),
  (9003, 7, now() - interval '3 hours', 'step', 'save', 'running', null), (9003, 8, now() - interval '3 hours', 'step', 'save', 'done', null), (9003, 9, now() - interval '3 hours', 'end', null, null, 'ok'),
  (9004, 1, now() - interval '40 seconds', 'step', 'fetch', 'running', null), (9004, 2, now() - interval '39 seconds', 'step', 'fetch', 'done', null), (9004, 3, now() - interval '39 seconds', 'step', 'read', 'running', null),
  (9004, 4, now() - interval '38 seconds', 'step', 'read', 'done', null), (9004, 5, now() - interval '38 seconds', 'step', 'build', 'running', null),
  (9005, 1, now() - interval '1 day', 'step', 'fetch', 'running', null), (9005, 2, now() - interval '1 day', 'step', 'fetch', 'done', null), (9005, 3, now() - interval '1 day', 'step', 'read', 'running', null),
  (9005, 4, now() - interval '1 day', 'step', 'read', 'done', null), (9005, 5, now() - interval '1 day', 'step', 'build', 'running', null), (9005, 6, now() - interval '1 day', 'step', 'build', 'failed', null),
  (9005, 7, now() - interval '1 day', 'end', null, null, 'ib_build_failed');
insert into job_run_events (job_id, seq, at, kind, step, done, total) values (9004, 6, now() - interval '20 seconds', 'progress', 'build', 2, 5);
insert into image_builds (recipe_id, image, job, state, actor_kind, actor, started_at, ended_at, size, image_id, step, code, log) values
  ('11111111-2222-3333-4444-555555555555', 'demo:6', 9003, 'ok', 'person', 'ines', now() - interval '3 hours', now() - interval '3 hours' + interval '108 seconds', 224395264,
   'sha256:' || encode(sha256(convert_to('image-id-6', 'UTF8')), 'hex'), null, null,
   '[{"At":"2026-12-22T09:14:03Z","Error":false,"Text":"Step 1/3 : FROM debian:13-slim"},{"At":"2026-12-22T09:14:12Z","Error":false,"Text":"Step 2/3 : RUN apt-get update && apt-get install -y curl git"},{"At":"2026-12-22T09:15:41Z","Error":false,"Text":"Step 3/3 : CMD [\"sleep\", \"infinity\"]"},{"At":"2026-12-22T09:15:42Z","Error":false,"Text":"Successfully built 3fa9c11b0d7e"}]'),
  ('11111111-2222-3333-4444-666666666666', 'backup-tools:1.2', 9004, 'running', 'person', 'ines', now() - interval '40 seconds', null, null, null, null, null,
   '[{"At":"2026-12-22T10:14:00Z","Error":false,"Text":"Fetching https://github.com/example/tools (branch main, folder backup-tools)"},{"At":"2026-12-22T10:14:21Z","Error":false,"Text":"Step 3/5 : RUN apt-get install -y restic rclone"}]'),
  ('11111111-2222-3333-4444-777777777777', 'wiki-export:latest', 9005, 'failed', 'ai', 'claude', now() - interval '1 day', now() - interval '1 day' + interval '2 minutes', null, null, 'build', 'build_failed',
   '[{"At":"2026-12-21T10:14:36Z","Error":false,"Text":"Step 2/4 : COPY package.json ./"},{"At":"2026-12-21T10:14:42Z","Error":false,"Text":"Step 3/4 : RUN npm ci"},{"At":"2026-12-21T10:14:45Z","Error":true,"Text":"npm error code EUSAGE"},{"At":"2026-12-21T10:14:48Z","Error":true,"Text":"npm error The `npm ci` command can only install with an existing package-lock.json"},{"At":"2026-12-21T10:14:51Z","Error":true,"Text":"The command ''/bin/sh -c npm ci'' returned a non-zero code: 1"}]');
