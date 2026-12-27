-- Admin portal (/admin). Admins sign in with the same email and password as the current kreyolmusic.com
-- admin (Supabase Auth); a profile whose public.tprofile role is 'admin' may sign in. What each admin may
-- manage (music, artists, events, news, community, business) and who manages admins (owners) is kept here,
-- with a log of every admin action and failed sign-ins for lockout.
-- Reads public.tprofile and auth.users; changes nothing outside the "fans" schema.
-- Additive only: three new tables and new functions in the "fans" schema. Safe to run twice.
-- Rollback: database/fans/012_admin.down.sql

begin;

create table if not exists fans.admin_access (
    user_id     uuid primary key,             -- auth.users.id / public.tprofile.id
    sections    text[] not null default '{}',
    is_owner    boolean not null default false,
    updated_at  timestamptz not null default now(),
    updated_by  uuid,
    constraint admin_access_sections check (
        sections <@ array['music', 'artists', 'events', 'news', 'community', 'business']::text[])
);

create table if not exists fans.admin_log (
    log_id      bigint generated always as identity primary key,
    user_id     uuid,
    email       text,
    action      text not null,
    detail      text,
    ip          inet,
    created_at  timestamptz not null default now()
);
create index if not exists admin_log_created on fans.admin_log (created_at desc);

create table if not exists fans.admin_login_failure (
    failure_id  bigint generated always as identity primary key,
    email       text not null,
    ip          inet,
    created_at  timestamptz not null
);
create index if not exists admin_login_failure_email on fans.admin_login_failure (email, created_at desc);

alter table fans.admin_access        enable row level security;
alter table fans.admin_log           enable row level security;
alter table fans.admin_login_failure enable row level security;
revoke all on fans.admin_access, fans.admin_log, fans.admin_login_failure from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.admin_access, fans.admin_log, fans.admin_login_failure from anon, authenticated;
    end if;
end $$;

-- The admin with this user id, while their profile's role is 'admin'. No row otherwise.
create or replace function fans.fn_public_admin_item(p_user_id uuid)
returns table (user_id uuid, display_name text, email text, sections text[], is_owner boolean)
language sql stable security definer set search_path = '' as $$
    select p.id, coalesce(nullif(btrim(p.display_name), ''), u.email::text), u.email::text,
           coalesce(a.sections, '{}'), coalesce(a.is_owner, false)
    from public.tprofile p
    join auth.users u on u.id = p.id
    left join fans.admin_access a on a.user_id = p.id
    where p.id = p_user_id and p.role = 'admin';
$$;

-- Every profile whose role is 'admin', owners first.
create or replace function fans.fn_public_admin_list()
returns table (user_id uuid, display_name text, email text, sections text[], is_owner boolean)
language sql stable security definer set search_path = '' as $$
    select p.id, coalesce(nullif(btrim(p.display_name), ''), u.email::text), u.email::text,
           coalesce(a.sections, '{}'), coalesce(a.is_owner, false)
    from public.tprofile p
    join auth.users u on u.id = p.id
    left join fans.admin_access a on a.user_id = p.id
    where p.role = 'admin'
    order by coalesce(a.is_owner, false) desc, lower(coalesce(nullif(btrim(p.display_name), ''), u.email::text));
$$;

-- Sets what an admin may manage. Only an owner may call it; an owner can't remove their own owner flag,
-- so there is always at least one owner. Returns 'ok', 'not_allowed', 'not_found' or 'last_owner'.
create or replace function fans.fn_public_admin_access_save(p_actor_id uuid, p_user_id uuid, p_sections text[],
    p_is_owner boolean, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not exists (select from fans.admin_access a join public.tprofile p on p.id = a.user_id
                   where a.user_id = p_actor_id and a.is_owner and p.role = 'admin') then
        return 'not_allowed';
    end if;
    if not exists (select from public.tprofile p where p.id = p_user_id and p.role = 'admin') then
        return 'not_found';
    end if;
    if p_user_id = p_actor_id and not p_is_owner then
        return 'last_owner';
    end if;
    insert into fans.admin_access (user_id, sections, is_owner, updated_at, updated_by)
    values (p_user_id, coalesce(p_sections, '{}'), p_is_owner, p_now, p_actor_id)
    on conflict (user_id) do update
        set sections = excluded.sections, is_owner = excluded.is_owner,
            updated_at = excluded.updated_at, updated_by = excluded.updated_by;
    return 'ok';
end $$;

-- True when this admin may manage the section (owners may manage every section).
create or replace function fans.fn_public_admin_can(p_user_id uuid, p_section text)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (select from fans.admin_access a join public.tprofile p on p.id = a.user_id
                   where a.user_id = p_user_id and p.role = 'admin' and (a.is_owner or p_section = any (a.sections)));
$$;

-- Admin log -------------------------------------------------------------------------------------
create or replace function fans.fn_public_admin_log_insert(p_user_id uuid, p_email text, p_action text,
    p_detail text, p_ip inet, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    insert into fans.admin_log (user_id, email, action, detail, ip, created_at)
    values (p_user_id, p_email, p_action, p_detail, p_ip, p_now);
$$;

create or replace function fans.fn_public_admin_log_list(p_limit integer)
returns table (log_id bigint, user_id uuid, email text, action text, detail text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select l.log_id, l.user_id, l.email, l.action, l.detail, l.created_at
    from fans.admin_log l order by l.created_at desc, l.log_id desc limit p_limit;
$$;

-- Sign-in lockout --------------------------------------------------------------------------------
create or replace function fans.fn_public_admin_failures_count(p_email text, p_since timestamptz)
returns integer language sql stable security definer set search_path = '' as $$
    select count(*)::integer from fans.admin_login_failure f where f.email = lower(p_email) and f.created_at >= p_since;
$$;

create or replace function fans.fn_public_admin_failure_insert(p_email text, p_ip inet, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    insert into fans.admin_login_failure (email, ip, created_at) values (lower(p_email), p_ip, p_now);
    delete from fans.admin_login_failure where created_at < p_now - interval '7 days';
$$;

create or replace function fans.fn_public_admin_failures_clear(p_email text)
returns void language sql security definer set search_path = '' as $$
    delete from fans.admin_login_failure where email = lower(p_email);
$$;

-- Community and business moderation by an admin ----------------------------------------------------
-- Admins are not fan members, so moderated_by stays empty; the admin log records who did it.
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

create or replace function fans.fn_public_admin_business_status_set(p_actor_id uuid, p_store_id bigint,
    p_status text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'business') then return 'not_allowed'; end if;
    if p_status not in ('pending', 'active', 'suspended') then return 'invalid'; end if;
    update fans.store set status = p_status, updated_at = p_now,
        approved_at = case when p_status = 'active' then coalesce(approved_at, p_now) else approved_at end,
        trial_ends_at = case when p_status = 'active' then coalesce(trial_ends_at, p_now + interval '6 months') else trial_ends_at end
    where store_id = p_store_id;
    get diagnostics n = row_count;
    return case when n = 1 then 'ok' else 'not_found' end;
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname like 'fn\_public\_admin\_%'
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
