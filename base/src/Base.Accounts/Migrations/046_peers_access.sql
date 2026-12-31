-- A person whose access the hub ended (users.hub_ended_at) stays 'active' in the app. Their own groups hold them no more than a blocked person: nobody sees
-- them there, nothing can be shared with them and no share of theirs or to them counts, until a new sign-in through the hub (AUTH-14). Nothing is deleted.
create or replace view person_peers as
  select a.user_id as person_id, b.user_id as peer_id
  from person_group_members a
  join person_group_members b on b.group_id = a.group_id and b.user_id <> a.user_id
  join users p on p.id = a.user_id and p.state = 'active' and p.hub_ended_at is null
  join users q on q.id = b.user_id and q.state = 'active' and q.hub_ended_at is null;
