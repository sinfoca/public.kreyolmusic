-- Kreyol Music: fans follow artists. Requires 001_fans_schema.sql. Additive only: one new table and new
-- functions in the "fans" schema; reads public.tartist through fn_public_artist_is_public and never writes
-- outside "fans". Safe to run twice. Rollback: database/fans/005_follow.down.sql

begin;

create table if not exists fans.artist_follow (
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    artist_id   integer not null,
    created_at  timestamptz not null default now(),
    primary key (member_id, artist_id)
);
create index if not exists artist_follow_artist on fans.artist_follow (artist_id);

alter table fans.artist_follow enable row level security;
revoke all on fans.artist_follow from public, anon, authenticated;

-- ---- Functions --------------------------------------------------------------------------------

-- How many fans follow an artist, and whether this member does (p_member_id may be null).
create or replace function fans.fn_public_follow_state(p_member_id uuid, p_artist_id integer)
returns table (followers bigint, following boolean)
language sql stable security definer set search_path = '' as $$
    select count(*)::bigint,
           coalesce(bool_or(f.member_id = p_member_id), false)
    from fans.artist_follow f
    where f.artist_id = p_artist_id
$$;

-- Follow (p_follow = true) or unfollow an artist. Only active members, only public artists.
-- Returns false when nothing could be done (unknown artist, inactive member).
create or replace function fans.fn_public_follow_set(p_member_id uuid, p_artist_id integer, p_follow boolean)
returns boolean
language plpgsql volatile security definer set search_path = '' as $$
begin
    if not exists (select 1 from fans.member m where m.member_id = p_member_id and m.status = 'active') then
        return false;
    end if;
    if p_follow then
        if not public.fn_public_artist_is_public(p_artist_id) then return false; end if;
        insert into fans.artist_follow (member_id, artist_id) values (p_member_id, p_artist_id)
        on conflict do nothing;
    else
        delete from fans.artist_follow f where f.member_id = p_member_id and f.artist_id = p_artist_id;
    end if;
    return true;
end $$;

-- The public artists a member follows, newest follow first.
create or replace function fans.fn_public_follow_mine(p_member_id uuid)
returns table (artist_id integer, artist_name text, image_url text, followed_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select a.artist_id::integer, btrim(a.artist_name)::text, a.artist_img_url::text, f.created_at
    from fans.artist_follow f
    join public.tartist a on a.artist_id = f.artist_id
    where f.member_id = p_member_id and public.fn_public_artist_is_public(a.artist_id)
    order by f.created_at desc
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname like 'fn\_public\_follow\_%'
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
