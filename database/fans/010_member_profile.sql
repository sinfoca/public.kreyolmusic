-- Kreyol Music fan profile, part 2: a profile photo, favourite genres, and privacy (a fan downloads everything
-- the site keeps about them, or deletes their account). Requires 009_member_location.sql. Additive only: one new
-- table, one nullable column on fans.member and new functions in the "fans" schema. Safe to run twice.
-- Rollback: database/fans/010_member_profile.down.sql

begin;

-- ---- Profile photo ----------------------------------------------------------------------------------
create table if not exists fans.member_photo (
    member_id  uuid primary key references fans.member(member_id) on delete cascade,
    image      bytea not null check (octet_length(image) between 1 and 1048576),
    image_type text not null check (image_type in ('image/jpeg', 'image/png', 'image/webp', 'image/gif')),
    updated_at timestamptz not null default now()
);
alter table fans.member_photo enable row level security;

-- What a fan's avatar shows: their photo, or (when image is null) their name for an initial. No row: no such fan.
create or replace function fans.fn_public_fan_member_avatar(p_member_id uuid)
returns table (display_name text, image bytea, image_type text, updated_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select m.display_name, p.image, p.image_type, coalesce(p.updated_at, m.updated_at)
    from fans.member m left join fans.member_photo p on p.member_id = m.member_id
    where m.member_id = p_member_id and m.status = 'active';
$$;

-- Sets the fan's photo, or removes it when p_image is null.
create or replace function fans.fn_public_fan_member_photo_save(p_member_id uuid, p_image bytea, p_image_type text,
    p_now timestamptz)
returns void language plpgsql security definer set search_path = '' as $$
begin
    if p_image is null then
        delete from fans.member_photo where member_id = p_member_id;
    else
        insert into fans.member_photo (member_id, image, image_type, updated_at)
        values (p_member_id, p_image, p_image_type, p_now)
        on conflict (member_id) do update set image = excluded.image, image_type = excluded.image_type,
            updated_at = excluded.updated_at;
    end if;
end $$;

-- ---- Favourite genres (slugs from the site's list) --------------------------------------------------
alter table fans.member add column if not exists genres text[];
do $$
begin
    if not exists (select from pg_constraint where conname = 'member_genres_size') then
        alter table fans.member add constraint member_genres_size check (genres is null or cardinality(genres) <= 12);
    end if;
end $$;

create or replace function fans.fn_public_fan_member_genres(p_member_id uuid)
returns text[] language sql stable security definer set search_path = '' as $$
    select coalesce(m.genres, '{}') from fans.member m where m.member_id = p_member_id;
$$;

create or replace function fans.fn_public_fan_member_genres_save(p_member_id uuid, p_genres text[], p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.member set genres = nullif(p_genres, '{}'), updated_at = p_now where member_id = p_member_id;
$$;

-- ---- Privacy ----------------------------------------------------------------------------------------
-- Everything kept about a fan, as one JSON document. Leaves out secrets (code and token hashes) and image
-- bytes; for their businesses it notes whether a logo or photos exist.
create or replace function fans.fn_public_fan_member_export(p_member_id uuid)
returns jsonb language sql stable security definer set search_path = '' as $$
    select jsonb_build_object(
        'member', to_jsonb(m) || jsonb_build_object('has_photo',
            exists (select 1 from fans.member_photo p where p.member_id = m.member_id)),
        'comments', coalesce((select jsonb_agg(to_jsonb(c) - 'member_id' order by c.created_at)
            from fans.comment c where c.member_id = m.member_id), '[]'::jsonb),
        'threads', coalesce((select jsonb_agg(to_jsonb(t) - 'member_id' order by t.created_at)
            from fans.thread t where t.member_id = m.member_id), '[]'::jsonb),
        'reactions', coalesce((select jsonb_agg(to_jsonb(r) - 'member_id' order by r.created_at)
            from fans.reaction r where r.member_id = m.member_id), '[]'::jsonb),
        'followed_artists', coalesce((select jsonb_agg(jsonb_build_object('artist_id', f.artist_id, 'since', f.created_at)
            order by f.created_at) from fans.artist_follow f where f.member_id = m.member_id), '[]'::jsonb),
        'businesses', coalesce((select jsonb_agg((to_jsonb(s) - 'member_id' - 'logo' - 'payment_ref')
                || jsonb_build_object('has_logo', s.logo is not null,
                    'photo_count', (select count(*) from fans.store_photo p where p.store_id = s.store_id))
            order by s.created_at) from fans.store s where s.member_id = m.member_id), '[]'::jsonb),
        'sign_ins', coalesce((select jsonb_agg(jsonb_build_object('created_at', k.created_at, 'expires_at', k.expires_at,
                'revoked_at', k.revoked_at, 'ip', k.ip, 'user_agent', k.user_agent) order by k.created_at)
            from fans.refresh_token k where k.member_id = m.member_id), '[]'::jsonb),
        'activity_log', coalesce((select jsonb_agg(jsonb_build_object('event', a.event, 'at', a.created_at, 'ip', a.ip,
                'user_agent', a.user_agent) order by a.created_at)
            from fans.audit_log a where a.member_id = m.member_id), '[]'::jsonb))
    from fans.member m where m.member_id = p_member_id;
$$;

-- Deletes a fan's account and everything that belongs to it: their comments, threads, reactions, follows,
-- businesses (with photos and visits), profile photo and sign-ins (by the tables' cascades), and their pending sign-in codes.
-- The security log keeps its rows without the email or the link to the account. False when there was no such fan.
create or replace function fans.fn_public_fan_member_delete(p_member_id uuid)
returns boolean language plpgsql security definer set search_path = '' as $$
declare v_email text;
begin
    select m.email into v_email from fans.member m where m.member_id = p_member_id;
    if v_email is null then return false; end if;
    update fans.audit_log a set email = null, ip = null, user_agent = null
    where a.member_id = p_member_id or lower(a.email) = lower(v_email);
    delete from fans.login_code c where lower(c.email) = lower(v_email);
    delete from fans.member m where m.member_id = p_member_id;
    return true;
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_fan_member_export', 'fn_public_fan_member_delete',
            'fn_public_fan_member_avatar', 'fn_public_fan_member_photo_save', 'fn_public_fan_member_genres',
            'fn_public_fan_member_genres_save')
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
