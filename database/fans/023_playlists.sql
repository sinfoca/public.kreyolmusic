-- Fan playlists: a member picks songs from the catalog, names the list and shares its page. Anyone with the link
-- can open and play a shared playlist ('link'); a 'private' one opens for its owner only.
-- review: 'new' (works by link, kept out of the public list and out of search engines), 'listed' (a moderator
-- approved it for the public Playlists page) or 'hidden' (a moderator took it down). Changing the title or the
-- description of a listed playlist sends it back to 'new'; a hidden one stays hidden until a moderator lifts it.
-- Additive only: two new tables and new fn_public_playlist_ functions in the "fans" schema. Reads public.ttrack,
-- trelease and tartist, never writes outside "fans". Safe to run twice. Requires 003_functions.sql and
-- public/001_public_functions.sql. Rollback: database/fans/023_playlists.down.sql

begin;

create table if not exists fans.playlist (
    playlist_id bigint generated always as identity primary key,
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    title       text not null check (length(btrim(title)) between 1 and 80),
    description text check (length(description) <= 300),
    visibility  text not null default 'link' check (visibility in ('link', 'private')),
    review      text not null default 'new' check (review in ('new', 'listed', 'hidden')),
    reviewed_by uuid references fans.member (member_id) on delete set null,
    reviewed_at timestamptz,
    created_at  timestamptz not null default now(),
    updated_at  timestamptz not null default now()
);
create index if not exists playlist_member on fans.playlist (member_id, updated_at desc);
create index if not exists playlist_review on fans.playlist (review, updated_at desc);

create table if not exists fans.playlist_track (
    playlist_id bigint not null references fans.playlist (playlist_id) on delete cascade,
    track_id    integer not null,
    position    integer not null,
    added_at    timestamptz not null default now(),
    primary key (playlist_id, track_id)
);

alter table fans.playlist enable row level security;
alter table fans.playlist_track enable row level security;
revoke all on fans.playlist, fans.playlist_track from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        execute 'revoke all on fans.playlist, fans.playlist_track from anon, authenticated';
    end if;
end $$;

-- ---- Songs ------------------------------------------------------------------------------------------

-- A song the public site shows (active, on a public release) that has a link to play it from.
create or replace function fans.fn_public_playlist_track_ok(p_track_id integer)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (
        select from public.ttrack t
        where t.track_id = p_track_id and t.track_status = 'ac' and btrim(coalesce(t.track_title, '')) <> ''
          and btrim(coalesce(t.track_external_platform_url1, '')) <> ''
          and public.fn_public_release_is_public(t.release_id::bigint));
$$;

-- One song, for the "Add to playlist" page.
create or replace function fans.fn_public_playlist_track_item(p_track_id integer)
returns table (track_id integer, track_title text, duration_seconds integer, platform_url text, artists text,
               release_id bigint, release_title text, cover_url text, label_id integer)
language sql stable security definer set search_path = '' as $$
    select t.track_id::integer, btrim(t.track_title)::text, t.track_duration_seconds::integer,
           t.track_external_platform_url1::text,
           (select string_agg(distinct btrim(a.artist_name), ', ')
            from public.ttrackartist ta join public.tartist a on a.artist_id = ta.artist_id
            where ta.track_id = t.track_id and public.fn_public_artist_is_public(a.artist_id))::text,
           r.release_id::bigint, btrim(r.release_title)::text, r.release_cover_url::text, r.label_id::integer
    from public.ttrack t join public.trelease r on r.release_id = t.release_id
    where t.track_id = p_track_id and fans.fn_public_playlist_track_ok(t.track_id::integer);
$$;

-- The songs of a playlist, in its order. Songs taken off the site since are left out.
create or replace function fans.fn_public_playlist_track_list(p_playlist_id bigint)
returns table (track_id integer, track_title text, duration_seconds integer, platform_url text, artists text,
               release_id bigint, release_title text, cover_url text, label_id integer)
language sql stable security definer set search_path = '' as $$
    select i.*
    from fans.playlist_track pt
    cross join lateral fans.fn_public_playlist_track_item(pt.track_id) i
    where pt.playlist_id = p_playlist_id
    order by pt.position, pt.track_id;
$$;

-- ---- Reading playlists ------------------------------------------------------------------------------

-- What the lists show about a playlist: its song count and the covers of its first albums (up to four).
create or replace function fans.fn_public_playlist_summary(p_playlist_id bigint)
returns table (track_count integer, covers text[])
language sql stable security definer set search_path = '' as $$
    with songs as (
        select r.release_cover_url as cover, pt.position
        from fans.playlist_track pt
        join public.ttrack t on t.track_id = pt.track_id
        join public.trelease r on r.release_id = t.release_id
        where pt.playlist_id = p_playlist_id and fans.fn_public_playlist_track_ok(pt.track_id)
    ), firsts as (
        select s.cover, min(s.position) as at from songs s
        where btrim(coalesce(s.cover, '')) <> '' group by s.cover order by 2 limit 4
    )
    select (select count(*) from songs)::integer,
           coalesce((select array_agg(f.cover::text order by f.at) from firsts f), '{}'::text[]);
$$;

-- A member's own playlists, last changed first. has_track: whether p_track_id (may be null) is already in it.
create or replace function fans.fn_public_playlist_mine(p_member_id uuid, p_track_id integer)
returns table (playlist_id bigint, title text, description text, visibility text, review text, owner_name text,
               updated_at timestamptz, track_count integer, covers text[], has_track boolean)
language sql stable security definer set search_path = '' as $$
    select p.playlist_id, p.title, p.description, p.visibility, p.review, m.display_name::text, p.updated_at,
           s.track_count, s.covers,
           exists (select from fans.playlist_track pt where pt.playlist_id = p.playlist_id and pt.track_id = p_track_id)
    from fans.playlist p
    join fans.member m on m.member_id = p.member_id
    cross join lateral fans.fn_public_playlist_summary(p.playlist_id) s
    where p.member_id = p_member_id
    order by p.updated_at desc, p.playlist_id desc;
$$;

-- One playlist, when this viewer (null = signed out) may open it: a shared one that isn't hidden, one of their
-- own, or any shared one for a moderator.
create or replace function fans.fn_public_playlist_item(p_playlist_id bigint, p_viewer uuid)
returns table (playlist_id bigint, title text, description text, visibility text, review text, owner_name text,
               updated_at timestamptz, track_count integer, covers text[], is_mine boolean)
language sql stable security definer set search_path = '' as $$
    select p.playlist_id, p.title, p.description, p.visibility, p.review, m.display_name::text, p.updated_at,
           s.track_count, s.covers, coalesce(p.member_id = p_viewer, false)
    from fans.playlist p
    join fans.member m on m.member_id = p.member_id
    cross join lateral fans.fn_public_playlist_summary(p.playlist_id) s
    where p.playlist_id = p_playlist_id
      and (p.member_id = p_viewer
           or (p.visibility = 'link' and m.status = 'active'
               and (p.review <> 'hidden'
                    or exists (select from fans.member v where v.member_id = p_viewer and v.status = 'active'
                               and v.role in ('moderator', 'admin')))));
$$;

-- The public list: approved, shared playlists that have songs, last changed first.
create or replace function fans.fn_public_playlist_list(p_limit integer)
returns table (playlist_id bigint, title text, description text, visibility text, review text, owner_name text,
               updated_at timestamptz, track_count integer, covers text[])
language sql stable security definer set search_path = '' as $$
    select p.playlist_id, p.title, p.description, p.visibility, p.review, m.display_name::text, p.updated_at,
           s.track_count, s.covers
    from fans.playlist p
    join fans.member m on m.member_id = p.member_id and m.status = 'active'
    cross join lateral fans.fn_public_playlist_summary(p.playlist_id) s
    where p.review = 'listed' and p.visibility = 'link' and s.track_count > 0
    order by p.updated_at desc, p.playlist_id desc
    limit greatest(p_limit, 0);
$$;

-- ---- Changing playlists -----------------------------------------------------------------------------

-- Creates (p_playlist_id null) or edits one of the member's playlists.
-- Returns the id and 'ok', or null and 'not_allowed' / 'not_found' / 'too_many' / 'invalid'.
create or replace function fans.fn_public_playlist_save(p_member_id uuid, p_playlist_id bigint, p_title text,
    p_description text, p_visibility text, p_now timestamptz)
returns table (playlist_id bigint, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id bigint;
    v_title text := btrim(coalesce(p_title, ''));
    v_description text := nullif(btrim(coalesce(p_description, '')), '');
begin
    -- Locks the member, so two requests at once cannot both pass the limit.
    perform 1 from fans.member m where m.member_id = p_member_id and m.status = 'active' for update;
    if not found then return query select null::bigint, 'not_allowed'::text; return; end if;
    if v_title = '' or length(v_title) > 80 or length(coalesce(v_description, '')) > 300
       or p_visibility is null or p_visibility not in ('link', 'private') then
        return query select null::bigint, 'invalid'::text; return;
    end if;
    if p_playlist_id is null then
        if (select count(*) from fans.playlist p where p.member_id = p_member_id) >= 50 then
            return query select null::bigint, 'too_many'::text; return;
        end if;
        insert into fans.playlist (member_id, title, description, visibility, created_at, updated_at)
        values (p_member_id, v_title, v_description, p_visibility, p_now, p_now)
        returning playlist.playlist_id into v_id;
        return query select v_id, 'ok'::text; return;
    end if;
    update fans.playlist p set
        review = case when p.review = 'listed' and (p.title, p.description) is distinct from (v_title, v_description)
                      then 'new' else p.review end,
        title = v_title, description = v_description, visibility = p_visibility, updated_at = p_now
    where p.playlist_id = p_playlist_id and p.member_id = p_member_id
    returning p.playlist_id into v_id;
    if v_id is null then return query select null::bigint, 'not_found'::text; return; end if;
    return query select v_id, 'ok'::text;
end $$;

create or replace function fans.fn_public_playlist_delete(p_member_id uuid, p_playlist_id bigint)
returns boolean language sql security definer set search_path = '' as $$
    with gone as (delete from fans.playlist p where p.playlist_id = p_playlist_id and p.member_id = p_member_id
                  returning p.playlist_id)
    select exists (select from gone);
$$;

-- Adds a song at the end. 'ok', 'already' (it was in the list), 'full' (100 songs) or 'not_found'.
create or replace function fans.fn_public_playlist_track_add(p_member_id uuid, p_playlist_id bigint,
    p_track_id integer, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    perform 1 from fans.playlist p join fans.member m on m.member_id = p.member_id and m.status = 'active'
    where p.playlist_id = p_playlist_id and p.member_id = p_member_id for update of p;
    if not found or not fans.fn_public_playlist_track_ok(p_track_id) then return 'not_found'; end if;
    if exists (select from fans.playlist_track t where t.playlist_id = p_playlist_id and t.track_id = p_track_id) then
        return 'already';
    end if;
    if (select count(*) from fans.playlist_track t where t.playlist_id = p_playlist_id) >= 100 then return 'full'; end if;
    insert into fans.playlist_track (playlist_id, track_id, position, added_at)
    select p_playlist_id, p_track_id, coalesce(max(t.position), 0) + 1, p_now
    from fans.playlist_track t where t.playlist_id = p_playlist_id;
    update fans.playlist p set updated_at = p_now where p.playlist_id = p_playlist_id;
    return 'ok';
end $$;

create or replace function fans.fn_public_playlist_track_remove(p_member_id uuid, p_playlist_id bigint,
    p_track_id integer, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    update fans.playlist p set updated_at = p_now where p.playlist_id = p_playlist_id and p.member_id = p_member_id;
    if not found then return false; end if;
    delete from fans.playlist_track t where t.playlist_id = p_playlist_id and t.track_id = p_track_id;
    return found;
end $$;

-- Moves a song one place up or down (it trades places with its visible neighbour). False at either end.
create or replace function fans.fn_public_playlist_track_move(p_member_id uuid, p_playlist_id bigint,
    p_track_id integer, p_up boolean, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare
    v_from integer;
    v_other integer;
    v_to integer;
begin
    perform 1 from fans.playlist p where p.playlist_id = p_playlist_id and p.member_id = p_member_id for update;
    if not found then return false; end if;
    select t.position into v_from from fans.playlist_track t
    where t.playlist_id = p_playlist_id and t.track_id = p_track_id;
    if v_from is null then return false; end if;
    select t.track_id, t.position into v_other, v_to from fans.playlist_track t
    where t.playlist_id = p_playlist_id and fans.fn_public_playlist_track_ok(t.track_id)
      and case when p_up then t.position < v_from else t.position > v_from end
    order by case when p_up then -t.position else t.position end limit 1;
    if v_other is null then return false; end if;
    update fans.playlist_track t set position = case when t.track_id = p_track_id then v_to else v_from end
    where t.playlist_id = p_playlist_id and t.track_id in (p_track_id, v_other);
    update fans.playlist p set updated_at = p_now where p.playlist_id = p_playlist_id;
    return true;
end $$;

-- ---- Moderation -------------------------------------------------------------------------------------

-- Shared playlists with songs, by review state, last changed first.
create or replace function fans.fn_public_playlist_moderation_list(p_review text, p_limit integer)
returns table (playlist_id bigint, title text, description text, visibility text, review text, owner_name text,
               updated_at timestamptz, track_count integer, covers text[], owner_email text)
language sql stable security definer set search_path = '' as $$
    select p.playlist_id, p.title, p.description, p.visibility, p.review, m.display_name::text, p.updated_at,
           s.track_count, s.covers, m.email::text
    from fans.playlist p
    join fans.member m on m.member_id = p.member_id
    cross join lateral fans.fn_public_playlist_summary(p.playlist_id) s
    where p.review = p_review and p.visibility = 'link' and s.track_count > 0
    order by p.updated_at desc, p.playlist_id desc
    limit greatest(p_limit, 0);
$$;

-- A moderator or admin lists, unlists ('new') or hides a playlist. False when it isn't allowed or doesn't exist.
create or replace function fans.fn_public_playlist_review_set(p_moderator_id uuid, p_playlist_id bigint,
    p_review text, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if p_review is null or p_review not in ('new', 'listed', 'hidden')
       or not exists (select from fans.member m where m.member_id = p_moderator_id and m.status = 'active'
                      and m.role in ('moderator', 'admin')) then
        return false;
    end if;
    update fans.playlist p set review = p_review, reviewed_by = p_moderator_id, reviewed_at = p_now
    where p.playlist_id = p_playlist_id;
    return found;
end $$;

-- ---- Privacy ----------------------------------------------------------------------------------------

-- The member's playlists for their data download. (Deleting the account deletes them, by the tables' cascades.)
create or replace function fans.fn_public_playlist_export(p_member_id uuid)
returns jsonb language sql stable security definer set search_path = '' as $$
    select coalesce(jsonb_agg((to_jsonb(p) - 'member_id' - 'reviewed_by') || jsonb_build_object('track_ids',
        coalesce((select jsonb_agg(t.track_id order by t.position) from fans.playlist_track t
                  where t.playlist_id = p.playlist_id), '[]'::jsonb)) order by p.created_at), '[]'::jsonb)
    from fans.playlist p where p.member_id = p_member_id;
$$;

-- ---- Who may call them ------------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname like 'fn\_public\_playlist\_%'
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
