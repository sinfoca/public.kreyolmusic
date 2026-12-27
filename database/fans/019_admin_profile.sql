-- Admin portal: My profile (/admin/profile). The signed-in admin edits their own public.tprofile row the way the
-- current kreyolmusic.com "Profile & preferences" page does: display name, photo, bio, preferred language,
-- community (culture) and the article digest email.
-- Requires 012_admin.sql. Additive only: new functions in the "fans" schema. An admin can change only their own
-- profile, and never its role.
-- Rollback: database/fans/019_admin_profile.down.sql

begin;

-- The signed-in admin's profile, with their sign-in email. No row unless the profile's role is 'admin'.
create or replace function fans.fn_public_admin_profile_item(p_user_id uuid)
returns table (user_id uuid, display_name text, email text, avatar_url text, bio text, language text, site_id integer,
               notify_articles boolean, created_at timestamptz, updated_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select p.id, nullif(btrim(p.display_name), '')::text, u.email::text, nullif(btrim(p.avatar_url), '')::text,
           p.bio::text, coalesce(nullif(btrim(p.language), ''), 'en')::text, coalesce(p.site_id, 0)::integer,
           coalesce(p.notify_articles, false), p.created_at, p.updated_at
    from public.tprofile p
    join auth.users u on u.id = p.id
    where p.id = p_user_id and p.role = 'admin';
$$;

-- Saves the signed-in admin's own profile.
-- p_site_id: 0 = General. p_set_avatar: false keeps the current photo; true sets it to p_avatar_url (null removes it).
-- Returns 'ok', 'not_found' (not an admin) or 'invalid'.
create or replace function fans.fn_public_admin_profile_save(p_user_id uuid, p_display_name text, p_bio text,
    p_language text, p_site_id integer, p_notify_articles boolean, p_set_avatar boolean, p_avatar_url text,
    p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if nullif(btrim(p_display_name), '') is null or length(btrim(p_display_name)) > 80
       or length(coalesce(p_bio, '')) > 1000
       or p_language not in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')
       or (coalesce(p_site_id, 0) <> 0 and not exists (select from public.tsite s where s.site_id = p_site_id)) then
        return 'invalid';
    end if;
    update public.tprofile p set
        display_name = btrim(p_display_name),
        bio = nullif(btrim(coalesce(p_bio, '')), ''),
        language = p_language,
        site_id = coalesce(p_site_id, 0),
        notify_articles = coalesce(p_notify_articles, false),
        avatar_url = case when p_set_avatar then p_avatar_url else p.avatar_url end,
        updated_at = p_now
    where p.id = p_user_id and p.role = 'admin';
    if not found then return 'not_found'; end if;
    return 'ok';
end $$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_admin_profile_item', 'fn_public_admin_profile_save')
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
