-- Functions for the fan portal: sign-in codes, members, refresh tokens, audit log, comments,
-- reactions, community threads and moderation. The web app calls only these (no inline SQL).
-- Naming: fn_public_fan_* and fn_public_social_*, parameters p_<name>. They live in the "fans"
-- schema, which the Supabase REST API does not expose.
--
-- SECURITY DEFINER with an empty search_path: every name is schema-qualified, and the web's
-- database role needs only USAGE on the schema and EXECUTE on these functions, no table rights.
-- Requires 001_fans_schema.sql and 002_social.sql. Idempotent. Undo: 003_functions.down.sql.

-- ---- Sign-in codes -----------------------------------------------------------------------------

create or replace function fans.fn_public_fan_code_count_email(p_email text, p_since timestamptz)
returns integer language sql stable security definer set search_path = '' as $$
    select count(*)::integer from fans.login_code where email = p_email and created_at >= p_since
$$;

create or replace function fans.fn_public_fan_code_count_ip(p_ip inet, p_since timestamptz)
returns integer language sql stable security definer set search_path = '' as $$
    select count(*)::integer from fans.login_code where ip = p_ip and created_at >= p_since
$$;

create or replace function fans.fn_public_fan_code_insert(p_email text, p_code_hash bytea, p_created_at timestamptz,
    p_expires_at timestamptz, p_ip inet, p_user_agent text)
returns void language sql security definer set search_path = '' as $$
    insert into fans.login_code (email, code_hash, created_at, expires_at, ip, user_agent)
    values (p_email, p_code_hash, p_created_at, p_expires_at, p_ip, left(p_user_agent, 400))
$$;

create or replace function fans.fn_public_fan_code_active_item(p_email text, p_now timestamptz)
returns table (code_id bigint, email text, code_hash bytea, created_at timestamptz, expires_at timestamptz, attempts smallint)
language sql stable security definer set search_path = '' as $$
    select c.code_id, c.email, c.code_hash, c.created_at, c.expires_at, c.attempts
    from fans.login_code c
    where c.email = p_email and c.consumed_at is null and c.expires_at > p_now
    order by c.created_at desc
    limit 1
$$;

create or replace function fans.fn_public_fan_code_attempt_add(p_code_id bigint)
returns integer language sql security definer set search_path = '' as $$
    update fans.login_code set attempts = attempts + 1 where code_id = p_code_id returning attempts::integer
$$;

-- True when this call consumed the code (false if it was already used).
create or replace function fans.fn_public_fan_code_consume(p_code_id bigint, p_now timestamptz)
returns boolean language sql security definer set search_path = '' as $$
    with u as (update fans.login_code set consumed_at = p_now
               where code_id = p_code_id and consumed_at is null returning 1)
    select exists (select 1 from u)
$$;

create or replace function fans.fn_public_fan_code_consume_all(p_email text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.login_code set consumed_at = p_now where email = p_email and consumed_at is null
$$;

-- ---- Members -----------------------------------------------------------------------------------

create or replace function fans.fn_public_fan_member_item(p_member_id uuid, p_email text)
returns table (member_id uuid, email text, display_name text, lang text, site_id integer, status text,
               created_at timestamptz, last_login_at timestamptz, terms_accepted_at timestamptz, role text)
language sql stable security definer set search_path = '' as $$
    select m.member_id, m.email, m.display_name, m.lang, m.site_id, m.status, m.created_at, m.last_login_at,
           m.terms_accepted_at, m.role
    from fans.member m
    where (p_member_id is not null and m.member_id = p_member_id)
       or (p_member_id is null and m.email = p_email)
$$;

-- A double submit returns the existing member instead of failing.
create or replace function fans.fn_public_fan_member_create(p_email text, p_lang text, p_now timestamptz)
returns table (member_id uuid, email text, display_name text, lang text, site_id integer, status text,
               created_at timestamptz, last_login_at timestamptz, terms_accepted_at timestamptz, role text)
language sql security definer set search_path = '' as $$
    insert into fans.member as m (email, lang, status, created_at, updated_at, verified_at)
    values (p_email, p_lang, 'pending', p_now, p_now, p_now)
    on conflict (email) do update set updated_at = excluded.updated_at
    returning m.member_id, m.email, m.display_name, m.lang, m.site_id, m.status, m.created_at, m.last_login_at,
              m.terms_accepted_at, m.role
$$;

create or replace function fans.fn_public_fan_member_login_record(p_member_id uuid, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.member set last_login_at = p_now, updated_at = p_now where member_id = p_member_id
$$;

create or replace function fans.fn_public_fan_member_profile_save(p_member_id uuid, p_display_name text, p_lang text,
    p_site_id integer, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.member
    set display_name = p_display_name, lang = p_lang, site_id = p_site_id,
        status = case when status = 'pending' then 'active' else status end,
        terms_accepted_at = coalesce(terms_accepted_at, p_now),
        updated_at = p_now
    where member_id = p_member_id
$$;

-- ---- Refresh tokens ----------------------------------------------------------------------------

create or replace function fans.fn_public_fan_token_insert(p_member_id uuid, p_token_hash bytea, p_family_id uuid,
    p_created_at timestamptz, p_expires_at timestamptz, p_ip inet, p_user_agent text)
returns void language sql security definer set search_path = '' as $$
    insert into fans.refresh_token (member_id, token_hash, family_id, created_at, expires_at, ip, user_agent)
    values (p_member_id, p_token_hash, p_family_id, p_created_at, p_expires_at, p_ip, left(p_user_agent, 400))
$$;

create or replace function fans.fn_public_fan_token_item(p_token_hash bytea)
returns table (token_id bigint, member_id uuid, token_hash bytea, family_id uuid, created_at timestamptz,
               expires_at timestamptz, revoked_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select t.token_id, t.member_id, t.token_hash, t.family_id, t.created_at, t.expires_at, t.revoked_at
    from fans.refresh_token t where t.token_hash = p_token_hash
$$;

-- True when this call revoked the token (false if it was already revoked).
create or replace function fans.fn_public_fan_token_revoke(p_token_id bigint, p_now timestamptz)
returns boolean language sql security definer set search_path = '' as $$
    with u as (update fans.refresh_token set revoked_at = p_now
               where token_id = p_token_id and revoked_at is null returning 1)
    select exists (select 1 from u)
$$;

-- Revokes a token family, or every token of a member. Give exactly one of the two.
create or replace function fans.fn_public_fan_token_revoke_all(p_family_id uuid, p_member_id uuid, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.refresh_token set revoked_at = p_now
    where revoked_at is null
      and ((p_family_id is not null and family_id = p_family_id)
           or (p_family_id is null and p_member_id is not null and member_id = p_member_id))
$$;

-- ---- Audit log ---------------------------------------------------------------------------------

create or replace function fans.fn_public_fan_audit_insert(p_member_id uuid, p_email text, p_event text, p_ip inet,
    p_user_agent text, p_detail text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    insert into fans.audit_log (member_id, email, event, ip, user_agent, detail, created_at)
    values (p_member_id, p_email, p_event, p_ip, left(p_user_agent, 400), p_detail, p_now)
$$;

-- ---- Comments and reactions --------------------------------------------------------------------
-- Public views expose a fan's display name, never their email.

-- Active comments, plus the viewer's own pending ones.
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

-- New comments always start inactive until a moderator approves them.
create or replace function fans.fn_public_social_comment_insert(p_target_type text, p_target_id bigint,
    p_member_id uuid, p_body text, p_now timestamptz)
returns table (comment_id bigint, target_type text, target_id bigint, member_id uuid, author_name text, body text,
               status text, created_at timestamptz)
language sql security definer set search_path = '' as $$
    with c as (
        insert into fans.comment (target_type, target_id, member_id, body, status, created_at, updated_at)
        values (p_target_type, p_target_id, p_member_id, p_body, 'inactive', p_now, p_now)
        returning *)
    select c.comment_id, c.target_type, c.target_id, c.member_id, coalesce(m.display_name, 'Fan'), c.body, c.status,
           c.created_at
    from c join fans.member m on m.member_id = c.member_id
$$;

-- Comments plus threads a fan posted since a time (for the posting limit).
create or replace function fans.fn_public_social_post_count(p_member_id uuid, p_since timestamptz)
returns integer language sql stable security definer set search_path = '' as $$
    select ((select count(*) from fans.comment where member_id = p_member_id and created_at >= p_since)
          + (select count(*) from fans.thread where member_id = p_member_id and created_at >= p_since))::integer
$$;

create or replace function fans.fn_public_social_reaction_list(p_target_type text, p_target_id bigint, p_viewer uuid)
returns table (emoji text, reaction_count integer, is_mine boolean)
language sql stable security definer set search_path = '' as $$
    select r.emoji, count(*)::integer, coalesce(bool_or(r.member_id = p_viewer), false)
    from fans.reaction r
    where r.target_type = p_target_type and r.target_id = p_target_id
    group by r.emoji
$$;

-- Removes the reaction if present, otherwise adds it, in one statement (a double click can't make
-- two rows). True when the reaction is now on.
create or replace function fans.fn_public_social_reaction_toggle(p_target_type text, p_target_id bigint,
    p_member_id uuid, p_emoji text, p_now timestamptz)
returns boolean language sql security definer set search_path = '' as $$
    with d as (
        delete from fans.reaction
        where target_type = p_target_type and target_id = p_target_id and member_id = p_member_id and emoji = p_emoji
        returning 1),
    i as (
        insert into fans.reaction (target_type, target_id, member_id, emoji, created_at)
        select p_target_type, p_target_id, p_member_id, p_emoji, p_now where not exists (select 1 from d)
        on conflict do nothing
        returning 1)
    select exists (select 1 from i)
$$;

-- ---- Community threads -------------------------------------------------------------------------

create or replace function fans.fn_public_social_thread_insert(p_member_id uuid, p_site_id integer, p_lang text,
    p_title text, p_body text, p_now timestamptz)
returns bigint language sql security definer set search_path = '' as $$
    insert into fans.thread (member_id, site_id, lang, title, body, status, created_at, updated_at)
    values (p_member_id, p_site_id, p_lang, p_title, p_body, 'inactive', p_now, p_now)
    returning thread_id
$$;

-- One thread (p_thread_id), or a page of threads: active ones plus the viewer's own, latest activity
-- first, optionally for one culture.
create or replace function fans.fn_public_social_thread_list(p_thread_id bigint, p_viewer uuid, p_site_id integer,
    p_limit integer, p_offset integer)
returns table (thread_id bigint, member_id uuid, author_name text, site_id integer, lang text, title text, body text,
               status text, created_at timestamptz, reply_count integer, last_activity_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select t.thread_id, t.member_id, coalesce(m.display_name, 'Fan'), t.site_id, t.lang, t.title, t.body, t.status,
           t.created_at, coalesce(c.n, 0)::integer, greatest(t.created_at, coalesce(c.last_at, t.created_at))
    from fans.thread t
    join fans.member m on m.member_id = t.member_id
    left join lateral (
        select count(*) as n, max(x.created_at) as last_at
        from fans.comment x
        where x.target_type = 'thread' and x.target_id = t.thread_id and x.status = 'active') c on true
    where (p_thread_id is not null and t.thread_id = p_thread_id)
       or (p_thread_id is null and (t.status = 'active' or t.member_id = p_viewer)
           and (p_site_id is null or t.site_id = p_site_id))
    order by 11 desc, t.thread_id desc
    limit p_limit offset p_offset
$$;

-- ---- Moderation --------------------------------------------------------------------------------

-- Comments and threads with a status, newest first. Includes the author's email for moderators.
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

-- Sets a comment's or thread's status ('active' / 'inactive'). True when the item exists.
-- The app checks the moderator's role before calling.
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

-- ---- Who may call them -------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname like 'fn\_public\_%'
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
