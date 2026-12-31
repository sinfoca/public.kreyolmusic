-- Rollback of 039_fan_moderation.sql: removes warnings, pauses and their history, and the "refused" mark on posts (refused
-- posts go back to the waiting list). Suspended accounts stay suspended. Deploy the site's previous version first.
begin;
drop function if exists fans.fn_public_admin_fan_list(uuid, uuid, text, text, timestamptz, integer, integer);
drop function if exists fans.fn_public_admin_fan_action_list(uuid, uuid);
drop function if exists fans.fn_public_admin_fan_post_list(uuid, uuid, integer);
drop function if exists fans.fn_public_admin_fan_act(uuid, text, uuid, text, text, timestamptz, boolean, timestamptz);
drop function if exists fans.fn_public_social_pause_until(uuid, timestamptz);
drop function if exists fans.fn_public_fan_action_export(uuid);
drop function if exists fans.fn_public_social_moderation_list(text, integer);

-- As they were in 003_functions.sql, 012_admin.sql and 022_thread_topics.sql.
create or replace function fans.fn_public_social_comment_list(p_target_type text, p_target_id bigint, p_viewer uuid,
    p_after_id bigint, p_limit integer)
returns table (comment_id bigint, target_type text, target_id bigint, member_id uuid, author_name text, body text,
               status text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select c.comment_id, c.target_type, c.target_id, c.member_id, coalesce(m.display_name, 'Fan'), c.body, c.status,
           c.created_at
    from fans.comment c
    join fans.member m on m.member_id = c.member_id
    where c.target_type = p_target_type and c.target_id = p_target_id and c.comment_id > p_after_id
      and (c.status = 'active' or c.member_id = p_viewer)
    order by c.comment_id
    limit p_limit
$$;

create or replace function fans.fn_public_social_thread_list(p_thread_id bigint, p_viewer uuid, p_site_id integer,
    p_topic_key text, p_limit integer, p_offset integer)
returns table (thread_id bigint, member_id uuid, author_name text, site_id integer, lang text, title text, body text,
               status text, created_at timestamptz, reply_count integer, last_activity_at timestamptz, topic_key text)
language sql stable security definer set search_path = '' as $$
    select t.thread_id, t.member_id, coalesce(m.display_name, 'Fan'), t.site_id, t.lang, t.title, t.body, t.status,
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

create or replace function fans.fn_public_social_moderation_list(p_status text, p_limit integer)
returns table (kind text, item_id bigint, target_type text, target_id bigint, author_name text, author_email text,
               title text, body text, status text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select * from (
        select 'comment'::text, c.comment_id, c.target_type, c.target_id, coalesce(m.display_name, 'Fan'),
               m.email, null::text, c.body, c.status, c.created_at
        from fans.comment c join fans.member m on m.member_id = c.member_id
        where c.status = p_status
        union all
        select 'thread'::text, t.thread_id, 'thread'::text, t.thread_id, coalesce(m.display_name, 'Fan'),
               m.email, t.title, t.body, t.status, t.created_at
        from fans.thread t join fans.member m on m.member_id = t.member_id
        where t.status = p_status
    ) x (kind, item_id, target_type, target_id, author_name, author_email, title, body, status, created_at)
    order by x.created_at desc, x.item_id desc
    limit p_limit
$$;

create or replace function fans.fn_public_social_status_set(p_kind text, p_item_id bigint, p_status text,
    p_moderator_id uuid, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    if p_kind = 'comment' then
        update fans.comment set status = p_status, moderated_by = p_moderator_id, moderated_at = p_now, updated_at = p_now
        where comment_id = p_item_id;
    elsif p_kind = 'thread' then
        update fans.thread set status = p_status, moderated_by = p_moderator_id, moderated_at = p_now, updated_at = p_now
        where thread_id = p_item_id;
    else
        raise exception 'unknown kind %', p_kind using errcode = '22023';
    end if;
    get diagnostics n = row_count;
    return n = 1;
end $$;

create or replace function fans.fn_public_admin_social_status_set(p_actor_id uuid, p_kind text, p_item_id bigint,
    p_status text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return 'not_allowed'; end if;
    if p_status not in ('active', 'inactive') then return 'invalid'; end if;
    if p_kind = 'comment' then
        update fans.comment set status = p_status, moderated_by = null, moderated_at = p_now, updated_at = p_now
        where comment_id = p_item_id;
    elsif p_kind = 'thread' then
        update fans.thread set status = p_status, moderated_by = null, moderated_at = p_now, updated_at = p_now
        where thread_id = p_item_id;
    else
        return 'invalid';
    end if;
    get diagnostics n = row_count;
    return case when n = 1 then 'ok' else 'not_found' end;
end $$;

alter table fans.comment drop column if exists refused_at;
alter table fans.thread drop column if exists refused_at;
alter table fans.member drop column if exists posting_paused_until;
drop table if exists fans.member_action;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname in ('fn_public_social_comment_list', 'fn_public_social_thread_list', 'fn_public_social_moderation_list',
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
