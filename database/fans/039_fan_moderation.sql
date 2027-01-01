-- Regulating fans: admins with the Community section warn a fan, pause their posting until a date, suspend the account,
-- or undo that, at /admin/fans. Each action is kept with its reason. Also gives posts a clear "refused": a post that a
-- moderator refuses or takes down stays 'inactive' but gets refused_at, so it leaves the waiting list.
-- Requires the files before it. Additive: one table, three columns, new functions; the site's
-- previous version keeps working, so run it BEFORE deploying the new version. Safe to run twice.
-- Rollback: database/fans/039_fan_moderation.down.sql

begin;

-- What was done about a fan --------------------------------------------------------------------------
create table if not exists fans.member_action (
    action_id   bigint generated always as identity primary key,
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    action      text not null,
    reason      text,
    until_at    timestamptz,
    actor_id    uuid not null,
    actor_name  text not null,
    created_at  timestamptz not null,
    constraint member_action_action check (action in ('warn', 'pause', 'suspend', 'restore')),
    constraint member_action_reason check (action = 'restore' or length(btrim(reason)) between 3 and 1000),
    constraint member_action_until check ((action = 'pause') = (until_at is not null))
);
create index if not exists member_action_member on fans.member_action (member_id, action_id desc);
alter table fans.member_action enable row level security;
do $$ begin
    revoke all on fans.member_action from public;
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.member_action from anon, authenticated;
    end if;
end $$;

-- Until then the fan can sign in but not post, react or vote in the community.
alter table fans.member add column if not exists posting_paused_until timestamptz;

-- Refused posts. What a moderator had already taken down counts as refused, once (a later updated_at means that the
-- author changed the poll since, so the thread waits for approval).
do $$ begin
    if not exists (select from information_schema.columns
                   where table_schema = 'fans' and table_name = 'thread' and column_name = 'refused_at') then
        alter table fans.thread add column refused_at timestamptz;
        alter table fans.comment add column refused_at timestamptz;
        update fans.thread set refused_at = moderated_at where status = 'inactive' and moderated_at = updated_at;
        update fans.comment set refused_at = moderated_at where status = 'inactive' and moderated_at = updated_at;
    end if;
end $$;

-- ---- Posts: 'refused' as a status of its own when reading ------------------------------------------

-- Active comments, plus the viewer's own waiting and refused ones.
create or replace function fans.fn_public_social_comment_list(p_target_type text, p_target_id bigint, p_viewer uuid,
    p_after_id bigint, p_limit integer)
returns table (comment_id bigint, target_type text, target_id bigint, member_id uuid, author_name text, body text,
               status text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select c.comment_id, c.target_type, c.target_id, c.member_id, coalesce(m.display_name, 'Fan'), c.body,
           case when c.status = 'inactive' and c.refused_at is not null then 'refused' else c.status end,
           c.created_at
    from fans.comment c
    join fans.member m on m.member_id = c.member_id
    where c.target_type = p_target_type and c.target_id = p_target_id and c.comment_id > p_after_id
      and (c.status = 'active' or c.member_id = p_viewer)
    order by c.comment_id
    limit p_limit
$$;

-- One thread (p_thread_id), or a page of threads: active ones plus the viewer's own, latest activity
-- first, optionally for one culture, one topic, or both.
create or replace function fans.fn_public_social_thread_list(p_thread_id bigint, p_viewer uuid, p_site_id integer,
    p_topic_key text, p_limit integer, p_offset integer)
returns table (thread_id bigint, member_id uuid, author_name text, site_id integer, lang text, title text, body text,
               status text, created_at timestamptz, reply_count integer, last_activity_at timestamptz, topic_key text)
language sql stable security definer set search_path = '' as $$
    select t.thread_id, t.member_id, coalesce(m.display_name, 'Fan'), t.site_id, t.lang, t.title, t.body,
           case when t.status = 'inactive' and t.refused_at is not null then 'refused' else t.status end,
           t.created_at, coalesce(c.n, 0)::integer, greatest(t.created_at, coalesce(c.last_at, t.created_at)), t.topic_key
    from fans.thread t
    join fans.member m on m.member_id = t.member_id
    left join lateral (
        select count(*) as n, max(x.created_at) as last_at
        from fans.comment x
        where x.target_type = 'thread' and x.target_id = t.thread_id and x.status = 'active') c on true
    where (p_thread_id is not null and t.thread_id = p_thread_id)
       or (p_thread_id is null and (t.status = 'active' or t.member_id = p_viewer)
           and (p_site_id is null or t.site_id = p_site_id)
           and (p_topic_key is null or t.topic_key = p_topic_key))
    order by 11 desc, t.thread_id desc
    limit p_limit offset p_offset
$$;

-- Comments and threads that are 'inactive' (waiting), 'active' or 'refused', newest first, with the author's email and id.
drop function if exists fans.fn_public_social_moderation_list(text, integer);
create or replace function fans.fn_public_social_moderation_list(p_status text, p_limit integer)
returns table (kind text, item_id bigint, target_type text, target_id bigint, author_name text, author_email text,
               title text, body text, status text, created_at timestamptz, member_id uuid)
language sql stable security definer set search_path = '' as $$
    select x.* from (
        select 'comment'::text, c.comment_id, c.target_type, c.target_id, coalesce(m.display_name, 'Fan'), m.email, null::text, c.body,
               case when c.status = 'inactive' and c.refused_at is not null then 'refused' else c.status end, c.created_at, c.member_id
        from fans.comment c join fans.member m on m.member_id = c.member_id
        union all
        select 'thread'::text, t.thread_id, 'thread'::text, t.thread_id, coalesce(m.display_name, 'Fan'), m.email, t.title, t.body,
               case when t.status = 'inactive' and t.refused_at is not null then 'refused' else t.status end, t.created_at, t.member_id
        from fans.thread t join fans.member m on m.member_id = t.member_id
    ) x (kind, item_id, target_type, target_id, author_name, author_email, title, body, status, created_at, member_id)
    where x.status = p_status
    order by x.created_at desc, x.item_id desc
    limit p_limit
$$;

-- Publishes ('active') or refuses / takes down ('inactive') a comment or thread. True when the item exists.
-- The app checks the moderator's role before calling.
create or replace function fans.fn_public_social_status_set(p_kind text, p_item_id bigint, p_status text,
    p_moderator_id uuid, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    if p_kind = 'comment' then
        update fans.comment set status = p_status, moderated_by = p_moderator_id, moderated_at = p_now,
            refused_at = case when p_status = 'inactive' then p_now end, updated_at = p_now
        where comment_id = p_item_id;
    elsif p_kind = 'thread' then
        update fans.thread set status = p_status, moderated_by = p_moderator_id, moderated_at = p_now,
            refused_at = case when p_status = 'inactive' then p_now end, updated_at = p_now
        where thread_id = p_item_id;
    else
        raise exception 'unknown kind %', p_kind using errcode = '22023';
    end if;
    get diagnostics n = row_count;
    return n = 1;
end $$;

-- The same by an admin. Admins are not fan members, so moderated_by stays empty; the admin log records who did it.
create or replace function fans.fn_public_admin_social_status_set(p_actor_id uuid, p_kind text, p_item_id bigint,
    p_status text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return 'not_allowed'; end if;
    if p_status not in ('active', 'inactive') then return 'invalid'; end if;
    if p_kind = 'comment' then
        update fans.comment set status = p_status, moderated_by = null, moderated_at = p_now,
            refused_at = case when p_status = 'inactive' then p_now end, updated_at = p_now
        where comment_id = p_item_id;
    elsif p_kind = 'thread' then
        update fans.thread set status = p_status, moderated_by = null, moderated_at = p_now,
            refused_at = case when p_status = 'inactive' then p_now end, updated_at = p_now
        where thread_id = p_item_id;
    else
        return 'invalid';
    end if;
    get diagnostics n = row_count;
    return case when n = 1 then 'ok' else 'not_found' end;
end $$;

-- ---- Fans ------------------------------------------------------------------------------------------

-- When the fan's pause ends, or null when they may post.
create or replace function fans.fn_public_social_pause_until(p_member_id uuid, p_now timestamptz)
returns timestamptz language sql stable security definer set search_path = '' as $$
    select m.posting_paused_until from fans.member m where m.member_id = p_member_id and m.posting_paused_until > p_now;
$$;

-- Fans with their posts and warnings, newest first: one (p_member_id), or those whose name or email contains p_query
-- (ignoring case and accents). p_show: 'limited' for paused and suspended fans, 'warned' for anyone ever warned, paused
-- or suspended, else all. Empty unless the caller has the Community section.
create or replace function fans.fn_public_admin_fan_list(p_actor_id uuid, p_member_id uuid, p_query text, p_show text,
    p_now timestamptz, p_limit integer, p_offset integer)
returns table (member_id uuid, display_name text, email text, lang text, role text, status text, created_at timestamptz,
               last_login_at timestamptz, paused_until timestamptz, posts integer, refused integer, warnings integer)
language sql stable security definer set search_path = '' as $$
    with q as (
        select regexp_replace(normalize(lower(btrim(coalesce(p_query, ''))), NFD), '[\u0300-\u036f]', '', 'g') as text
    ), f as (
        select m.* from fans.member m, q
        where fans.fn_public_admin_can(p_actor_id, 'community')
          and (p_member_id is null or m.member_id = p_member_id)
          and (q.text = '' or position(q.text in m.email) > 0 or position(q.text in
               regexp_replace(normalize(lower(coalesce(m.display_name, '')), NFD), '[\u0300-\u036f]', '', 'g')) > 0)
          and case p_show
                when 'limited' then m.status = 'suspended' or coalesce(m.posting_paused_until > p_now, false)
                when 'warned' then exists (select from fans.member_action a where a.member_id = m.member_id)
                else true end
        order by m.created_at desc, m.member_id
        limit greatest(p_limit, 0) offset greatest(p_offset, 0)
    )
    select f.member_id, f.display_name, f.email, f.lang, f.role, f.status, f.created_at, f.last_login_at,
           case when f.posting_paused_until > p_now then f.posting_paused_until end,
           ((select count(*) from fans.comment c where c.member_id = f.member_id)
             + (select count(*) from fans.thread t where t.member_id = f.member_id))::integer,
           ((select count(*) from fans.comment c where c.member_id = f.member_id and c.status = 'inactive' and c.refused_at is not null)
             + (select count(*) from fans.thread t where t.member_id = f.member_id and t.status = 'inactive' and t.refused_at is not null))::integer,
           (select count(*) from fans.member_action a where a.member_id = f.member_id and a.action = 'warn')::integer
    from f order by f.created_at desc, f.member_id;
$$;

-- What was done about a fan, latest first.
create or replace function fans.fn_public_admin_fan_action_list(p_actor_id uuid, p_member_id uuid)
returns table (action text, reason text, until_at timestamptz, actor_name text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select a.action, a.reason, a.until_at, a.actor_name, a.created_at
    from fans.member_action a
    where a.member_id = p_member_id and fans.fn_public_admin_can(p_actor_id, 'community')
    order by a.action_id desc;
$$;

-- A fan's comments and threads, whatever their status, latest first. Same columns as the moderation list.
create or replace function fans.fn_public_admin_fan_post_list(p_actor_id uuid, p_member_id uuid, p_limit integer)
returns table (kind text, item_id bigint, target_type text, target_id bigint, author_name text, author_email text,
               title text, body text, status text, created_at timestamptz, member_id uuid)
language sql stable security definer set search_path = '' as $$
    select x.* from (
        select 'comment'::text, c.comment_id, c.target_type, c.target_id, coalesce(m.display_name, 'Fan'), m.email, null::text, c.body,
               case when c.status = 'inactive' and c.refused_at is not null then 'refused' else c.status end, c.created_at, c.member_id
        from fans.comment c join fans.member m on m.member_id = c.member_id and c.member_id = p_member_id
        union all
        select 'thread'::text, t.thread_id, 'thread'::text, t.thread_id, coalesce(m.display_name, 'Fan'), m.email, t.title, t.body,
               case when t.status = 'inactive' and t.refused_at is not null then 'refused' else t.status end, t.created_at, t.member_id
        from fans.thread t join fans.member m on m.member_id = t.member_id and t.member_id = p_member_id
    ) x (kind, item_id, target_type, target_id, author_name, author_email, title, body, status, created_at, member_id)
    where fans.fn_public_admin_can(p_actor_id, 'community')
    order by x.created_at desc, x.item_id desc
    limit p_limit
$$;

-- Warns, pauses, suspends or restores a fan, and with p_take_down refuses everything they posted.
-- Returns ok, unchanged (nothing to undo, or suspended already), moderator (they moderate the site: an owner removes that
-- first), not_allowed, not_found or invalid.
create or replace function fans.fn_public_admin_fan_act(p_actor_id uuid, p_actor_name text, p_member_id uuid, p_action text,
    p_reason text, p_until timestamptz, p_take_down boolean, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare m record;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return 'not_allowed'; end if;
    if p_action not in ('warn', 'pause', 'suspend', 'restore') or (p_action = 'pause' and coalesce(p_until <= p_now, true))
       or (p_action <> 'restore' and length(btrim(coalesce(p_reason, ''))) not between 3 and 1000) then return 'invalid'; end if;
    select f.status, f.role, f.display_name, coalesce(f.posting_paused_until > p_now, false) as paused into m
    from fans.member f where f.member_id = p_member_id for update;
    if not found then return 'not_found'; end if;
    if p_action = 'restore' then
        if m.status <> 'suspended' and not m.paused then return 'unchanged'; end if;
        update fans.member f set posting_paused_until = null, updated_at = p_now,
            status = case when f.status <> 'suspended' then f.status when f.display_name is null then 'pending' else 'active' end
        where f.member_id = p_member_id;
    else
        if m.role in ('moderator', 'admin') then return 'moderator'; end if;
        if m.status = 'suspended' then return 'unchanged'; end if;
        if p_action = 'pause' then
            update fans.member f set posting_paused_until = p_until, updated_at = p_now where f.member_id = p_member_id;
        elsif p_action = 'suspend' then
            update fans.member f set status = 'suspended', posting_paused_until = null, updated_at = p_now where f.member_id = p_member_id;
            update fans.refresh_token k set revoked_at = p_now where k.member_id = p_member_id and k.revoked_at is null;
        end if;
        if p_take_down then
            update fans.comment c set status = 'inactive', moderated_by = null, moderated_at = p_now, refused_at = p_now, updated_at = p_now
            where c.member_id = p_member_id and (c.status = 'active' or c.refused_at is null);
            update fans.thread t set status = 'inactive', moderated_by = null, moderated_at = p_now, refused_at = p_now, updated_at = p_now
            where t.member_id = p_member_id and (t.status = 'active' or t.refused_at is null);
        end if;
    end if;
    insert into fans.member_action (member_id, action, reason, until_at, actor_id, actor_name, created_at)
    values (p_member_id, p_action, case when p_action <> 'restore' then btrim(p_reason) end,
            case when p_action = 'pause' then p_until end, p_actor_id, p_actor_name, p_now);
    return 'ok';
end $$;

-- What was done about the fan, for their own data download: the reasons, not who in the team did it.
create or replace function fans.fn_public_fan_action_export(p_member_id uuid)
returns jsonb language sql stable security definer set search_path = '' as $$
    select coalesce(jsonb_agg(jsonb_build_object('action', a.action, 'reason', a.reason, 'until', a.until_at, 'at', a.created_at)
        order by a.action_id), '[]'::jsonb)
    from fans.member_action a where a.member_id = p_member_id;
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_admin\_fan\_%' or p.proname in ('fn_public_social_pause_until', 'fn_public_fan_action_export')
            or p.proname in ('fn_public_social_comment_list', 'fn_public_social_thread_list', 'fn_public_social_moderation_list',
            'fn_public_social_status_set', 'fn_public_admin_social_status_set'))
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
end $$;

commit;
