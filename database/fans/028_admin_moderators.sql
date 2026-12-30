-- Kreyol Music admin: owners choose the site's moderators at /admin/moderators.
-- A moderator is a fan account (fans.member) whose role is 'moderator': they approve or take down comments, threads,
-- businesses and playlists on the site, and can't open the admin. The role column already exists (002_social.sql).
-- Requires 012_admin.sql and 027_translation.sql (fn_public_admin_is_owner). Additive only: three new functions, no
-- table change, so the site's previous version keeps working: run it BEFORE deploying the new version. Safe to run twice.
-- Rollback: database/fans/028_admin_moderators.down.sql

begin;

-- Everyone who can moderate the site, by name. Empty unless the caller is an owner.
create or replace function fans.fn_public_admin_moderator_list(p_actor_id uuid)
returns table (member_id uuid, display_name text, email text, role text, status text, created_at timestamptz, last_login_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select m.member_id, m.display_name, m.email, m.role, m.status, m.created_at, m.last_login_at
    from fans.member m
    where m.role in ('moderator', 'admin') and fans.fn_public_admin_is_owner(p_actor_id)
    order by lower(coalesce(m.display_name, m.email)), m.member_id;
$$;

-- Active fans whose name or email contains the text, ignoring case and accents; names that start with it come first.
-- Moderators are included, so the page can say that they already are. Empty unless the caller is an owner.
create or replace function fans.fn_public_admin_moderator_search(p_actor_id uuid, p_query text, p_limit integer)
returns table (member_id uuid, display_name text, email text, role text, status text, created_at timestamptz, last_login_at timestamptz)
language sql stable security definer set search_path = '' as $$
    with q as (
        select regexp_replace(normalize(lower(btrim(p_query)), NFD), '[\u0300-\u036f]', '', 'g') as text
    ), f as (
        select m.*, regexp_replace(normalize(lower(coalesce(m.display_name, '')), NFD), '[\u0300-\u036f]', '', 'g') as plain_name
        from fans.member m
        where m.status = 'active' and fans.fn_public_admin_is_owner(p_actor_id)
    )
    select f.member_id, f.display_name, f.email, f.role, f.status, f.created_at, f.last_login_at
    from f, q
    where length(q.text) >= 2 and (position(q.text in f.plain_name) > 0 or position(q.text in f.email) > 0)
    order by starts_with(f.plain_name, q.text) desc, f.plain_name, f.member_id
    limit p_limit;
$$;

-- Makes an active fan a moderator, or a moderator (or site admin) a fan again. Only an owner may call it.
-- Returns ok, unchanged (they already were), not_allowed or not_found, with the member's name for the log.
create or replace function fans.fn_public_admin_moderator_set(p_actor_id uuid, p_member_id uuid, p_moderator boolean, p_now timestamptz)
returns table (outcome text, display_name text) language plpgsql security definer set search_path = '' as $$
declare m record;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then
        return query select 'not_allowed', null::text;
        return;
    end if;
    select f.display_name, f.role, f.status into m from fans.member f where f.member_id = p_member_id for update;
    if not found or (p_moderator and m.status <> 'active') then
        return query select 'not_found', null::text;
        return;
    end if;
    if p_moderator = (m.role in ('moderator', 'admin')) then
        return query select 'unchanged', m.display_name;
        return;
    end if;
    update fans.member f set role = case when p_moderator then 'moderator' else 'fan' end, updated_at = p_now
    where f.member_id = p_member_id;
    return query select 'ok', m.display_name;
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname like 'fn\_public\_admin\_moderator\_%'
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
