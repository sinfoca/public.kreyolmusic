-- Admin accounts and sign-in: adding an admin by emailed invitation, "forgot password", and two-factor sign-in
-- (a code from an authenticator app) for every admin.
-- Run it before deploying the site version that uses it. The previous version keeps working with it.
-- Additive: two new tables and new functions in the "fans" schema. Safe to run twice.
-- The functions write to Supabase Auth only when someone uses an emailed link: a new password for an admin
-- (auth.users.encrypted_password, and their Supabase sessions end), or a new account for an invited admin
-- (auth.users and auth.identities, the rows Supabase Auth itself writes at sign-up).
-- Rollback: database/fans/037_admin_security.down.sql

begin;

-- An admin's two-factor set-up. No row, or no secret: they set it up at their next sign-in.
create table if not exists fans.admin_security (
    user_id        uuid primary key,             -- auth.users.id / public.tprofile.id
    totp_secret    text,                         -- encrypted by the site; useless without the site's keys
    totp_last_step bigint not null default 0,    -- the last 30-second step used, so a code works once
    enrolled_at    timestamptz,
    recovery_codes bytea[] not null default '{}', -- SHA-256 of each unused recovery code
    session_stamp  uuid not null default gen_random_uuid() -- a new value ends every session of this admin
);

-- Links sent by email: a password reset (30 minutes) or an invitation (7 days). Only the hash is kept.
create table if not exists fans.admin_link (
    link_id      bigint generated always as identity primary key,
    kind         text not null check (kind in ('reset', 'invite')),
    token_hash   bytea not null unique,
    email        text not null,
    display_name text,
    sections     text[] not null default '{}' check (
        sections <@ array['music', 'artists', 'events', 'news', 'community', 'business']::text[]),
    is_owner     boolean not null default false,
    created_by   uuid,
    created_at   timestamptz not null,
    expires_at   timestamptz not null,
    used_at      timestamptz
);
create index if not exists admin_link_email on fans.admin_link (email, kind, created_at desc);

alter table fans.admin_security enable row level security;
alter table fans.admin_link     enable row level security;
revoke all on fans.admin_security, fans.admin_link from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.admin_security, fans.admin_link from anon, authenticated;
    end if;
end $$;

create or replace function fans.fn_public_admin_is_owner(p_user_id uuid)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (select from fans.admin_access a join public.tprofile p on p.id = a.user_id
                   where a.user_id = p_user_id and a.is_owner and p.role = 'admin');
$$;

-- Two-factor ---------------------------------------------------------------------------------------
create or replace function fans.fn_public_admin_security_item(p_user_id uuid)
returns table (totp_secret text, enrolled_at timestamptz, recovery_left integer, session_stamp uuid)
language sql stable security definer set search_path = '' as $$
    select s.totp_secret, s.enrolled_at, cardinality(s.recovery_codes), s.session_stamp
    from fans.admin_security s join public.tprofile p on p.id = s.user_id
    where s.user_id = p_user_id and p.role = 'admin';
$$;

-- Who has two-factor set up, for the Admins page.
create or replace function fans.fn_public_admin_security_list()
returns table (user_id uuid, enrolled_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select s.user_id, s.enrolled_at from fans.admin_security s where s.totp_secret is not null;
$$;

-- Saves an authenticator app and its recovery codes, and ends every other session. Returns the new stamp; null when
-- the profile is not an admin, or when one is set up already and p_replace is false.
create or replace function fans.fn_public_admin_totp_set(p_user_id uuid, p_secret text, p_step bigint,
    p_recovery bytea[], p_replace boolean, p_now timestamptz)
returns uuid language plpgsql security definer set search_path = '' as $$
declare v_stamp uuid;
begin
    if not exists (select from public.tprofile p where p.id = p_user_id and p.role = 'admin') then return null; end if;
    insert into fans.admin_security as s (user_id, totp_secret, totp_last_step, enrolled_at, recovery_codes)
    values (p_user_id, p_secret, p_step, p_now, p_recovery)
    on conflict (user_id) do update
        set totp_secret = excluded.totp_secret, totp_last_step = excluded.totp_last_step, enrolled_at = excluded.enrolled_at,
            recovery_codes = excluded.recovery_codes, session_stamp = gen_random_uuid()
        where p_replace or s.totp_secret is null
    returning s.session_stamp into v_stamp;
    return v_stamp;
end $$;

-- Uses up a code's 30-second step. False when that step, or a later one, was used before.
create or replace function fans.fn_public_admin_totp_use(p_user_id uuid, p_step bigint)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    update fans.admin_security s set totp_last_step = p_step where s.user_id = p_user_id and s.totp_last_step < p_step;
    return found;
end $$;

-- Uses up a recovery code. False when it isn't one of theirs.
create or replace function fans.fn_public_admin_recovery_use(p_user_id uuid, p_hash bytea)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    update fans.admin_security s set recovery_codes = array_remove(s.recovery_codes, p_hash)
    where s.user_id = p_user_id and p_hash = any (s.recovery_codes);
    return found;
end $$;

-- An owner clears another admin's two-factor (a lost phone and no recovery codes). They set it up again at next sign-in.
create or replace function fans.fn_public_admin_totp_reset(p_actor_id uuid, p_user_id uuid)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if p_actor_id = p_user_id or not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    update fans.admin_security s
    set totp_secret = null, enrolled_at = null, recovery_codes = '{}', session_stamp = gen_random_uuid()
    where s.user_id = p_user_id and s.totp_secret is not null;
    return case when found then 'ok' else 'not_found' end;
end $$;

-- Forgot password ----------------------------------------------------------------------------------
-- Keeps a reset link for an admin. False when the email is not an admin's or it asked p_max times since p_since.
create or replace function fans.fn_public_admin_reset_create(p_email text, p_hash bytea, p_now timestamptz,
    p_expires timestamptz, p_since timestamptz, p_max integer)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if not exists (select from auth.users u join public.tprofile p on p.id = u.id
                   where lower(u.email) = p_email and p.role = 'admin') then
        return false;
    end if;
    perform pg_advisory_xact_lock(hashtext('fans.admin_link:' || p_email));
    if (select count(*) from fans.admin_link l where l.email = p_email and l.kind = 'reset' and l.created_at >= p_since) >= p_max then
        return false;
    end if;
    delete from fans.admin_link l where l.kind = 'reset' and l.created_at < p_now - interval '7 days';
    insert into fans.admin_link (kind, token_hash, email, created_at, expires_at)
    values ('reset', p_hash, p_email, p_now, p_expires);
    return true;
end $$;

-- What an emailed link is for. No row when it is unknown, used, expired or no longer valid.
create or replace function fans.fn_public_admin_link_item(p_hash bytea, p_now timestamptz)
returns table (kind text, email text, display_name text, has_account boolean)
language sql stable security definer set search_path = '' as $$
    select l.kind, l.email, l.display_name,
           exists (select from auth.users u where lower(u.email) = l.email
                   and u.email_confirmed_at is not null and coalesce(u.encrypted_password, '') <> '')
    from fans.admin_link l
    where l.token_hash = p_hash and l.used_at is null and l.expires_at > p_now
      and case l.kind
              when 'invite' then fans.fn_public_admin_is_owner(l.created_by)
              else exists (select from auth.users u join public.tprofile p on p.id = u.id
                           where lower(u.email) = l.email and p.role = 'admin')
          end;
$$;

-- Sets the new password (already hashed with bcrypt, as Supabase Auth stores it) and uses up every reset link of
-- that email. Two-factor stays as it is. Returns the admin, or no row when the link is no longer valid.
create or replace function fans.fn_public_admin_password_reset(p_hash bytea, p_password_hash text, p_now timestamptz)
returns table (user_id uuid, email text) language plpgsql security definer set search_path = '' as $$
declare v_email text; v_id uuid;
begin
    if p_password_hash !~ '^\$2[aby]\$1[0-4]\$.{53}$' then return; end if;
    update fans.admin_link l set used_at = p_now
    where l.token_hash = p_hash and l.kind = 'reset' and l.used_at is null and l.expires_at > p_now
    returning l.email into v_email;
    if v_email is null then return; end if;
    select u.id into v_id from auth.users u join public.tprofile p on p.id = u.id
    where lower(u.email) = v_email and p.role = 'admin';
    if v_id is null then return; end if;

    update fans.admin_link l set used_at = p_now where l.email = v_email and l.kind = 'reset' and l.used_at is null;
    update auth.users u
    set encrypted_password = p_password_hash, email_confirmed_at = coalesce(u.email_confirmed_at, p_now), updated_at = p_now
    where u.id = v_id;
    delete from auth.sessions s where s.user_id = v_id;
    update fans.admin_security s set session_stamp = gen_random_uuid() where s.user_id = v_id;
    return query select v_id, v_email;
end $$;

-- Invitations --------------------------------------------------------------------------------------
-- Keeps an invitation, replacing an earlier one to the same email. Returns 'ok', 'not_allowed' or 'already_admin'.
create or replace function fans.fn_public_admin_invite_create(p_actor_id uuid, p_email text, p_display_name text,
    p_sections text[], p_is_owner boolean, p_hash bytea, p_now timestamptz, p_expires timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    if exists (select from auth.users u join public.tprofile p on p.id = u.id
               where lower(u.email) = p_email and p.role = 'admin') then
        return 'already_admin';
    end if;
    delete from fans.admin_link l where l.kind = 'invite' and l.email = p_email and l.used_at is null;
    insert into fans.admin_link (kind, token_hash, email, display_name, sections, is_owner, created_by, created_at, expires_at)
    values ('invite', p_hash, p_email, p_display_name, coalesce(p_sections, '{}'), p_is_owner, p_actor_id, p_now, p_expires);
    return 'ok';
end $$;

create or replace function fans.fn_public_admin_invite_list()
returns table (link_id bigint, email text, display_name text, sections text[], is_owner boolean,
    created_at timestamptz, expires_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select l.link_id, l.email, l.display_name, l.sections, l.is_owner, l.created_at, l.expires_at
    from fans.admin_link l where l.kind = 'invite' and l.used_at is null order by l.created_at desc;
$$;

-- Withdraws an invitation. Returns the email it went to, or null.
create or replace function fans.fn_public_admin_invite_cancel(p_actor_id uuid, p_link_id bigint)
returns text language plpgsql security definer set search_path = '' as $$
declare v_email text;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return null; end if;
    delete from fans.admin_link l where l.link_id = p_link_id and l.kind = 'invite' and l.used_at is null
    returning l.email into v_email;
    return v_email;
end $$;

-- Makes the invited person an admin with the sections the owner chose. Someone who already has an account keeps it
-- and its password; anyone else gets a new account with this password hash. An account whose email was never confirmed
-- may have been opened by somebody else, so it gets the new password too. Returns the admin, or no row when the
-- link is no longer valid, or when a new account needs a password and none was sent.
create or replace function fans.fn_public_admin_invite_accept(p_hash bytea, p_display_name text, p_password_hash text, p_now timestamptz)
returns table (user_id uuid, email text) language plpgsql security definer set search_path = '' as $$
declare v_link fans.admin_link; v_id uuid; v_name text;
begin
    select * into v_link from fans.admin_link l
    where l.token_hash = p_hash and l.kind = 'invite' and l.used_at is null and l.expires_at > p_now for update;
    if v_link.link_id is null or not fans.fn_public_admin_is_owner(v_link.created_by) then return; end if;
    v_name := coalesce(nullif(btrim(p_display_name), ''), v_link.display_name, v_link.email);

    select u.id into v_id from auth.users u where lower(u.email) = v_link.email;
    if v_id is null then
        if p_password_hash is null or p_password_hash !~ '^\$2[aby]\$1[0-4]\$.{53}$' then return; end if;
        v_id := gen_random_uuid();
        -- Supabase Auth can't read a null in the token columns, so they are empty texts.
        insert into auth.users (instance_id, id, aud, role, email, encrypted_password, email_confirmed_at,
            confirmation_token, recovery_token, email_change_token_new, email_change,
            raw_app_meta_data, raw_user_meta_data, created_at, updated_at)
        values ('00000000-0000-0000-0000-000000000000', v_id, 'authenticated', 'authenticated', v_link.email, p_password_hash, p_now,
            '', '', '', '',
            '{"provider": "email", "providers": ["email"]}', jsonb_build_object('display_name', v_name), p_now, p_now);
        insert into auth.identities (provider_id, user_id, identity_data, provider, last_sign_in_at, created_at, updated_at)
        values (v_id::text, v_id, jsonb_build_object('sub', v_id::text, 'email', v_link.email, 'email_verified', true,
            'phone_verified', false), 'email', p_now, p_now, p_now);
    else
        if exists (select from auth.users u where u.id = v_id
                   and (u.email_confirmed_at is null or coalesce(u.encrypted_password, '') = '')) then
            if p_password_hash is null or p_password_hash !~ '^\$2[aby]\$1[0-4]\$.{53}$' then return; end if;
            update auth.users u set encrypted_password = p_password_hash, email_confirmed_at = p_now, updated_at = p_now where u.id = v_id;
            delete from auth.sessions s where s.user_id = v_id;
        end if;
    end if;

    -- A new account's profile was just made by the trigger on auth.users; someone else's keeps its name.
    insert into public.tprofile as p (id, display_name, role) values (v_id, v_name, 'admin')
    on conflict (id) do update
        set role = 'admin', display_name = coalesce(nullif(btrim(p.display_name), ''), excluded.display_name), updated_at = p_now;
    insert into fans.admin_access (user_id, sections, is_owner, updated_at, updated_by)
    values (v_id, v_link.sections, v_link.is_owner, p_now, v_link.created_by)
    on conflict on constraint admin_access_pkey do update
        set sections = excluded.sections, is_owner = excluded.is_owner, updated_at = excluded.updated_at, updated_by = excluded.updated_by;
    update fans.admin_link l set used_at = p_now where l.link_id = v_link.link_id;
    return query select v_id, v_link.email;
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
