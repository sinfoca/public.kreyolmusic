-- Admin portal: Artists (/admin/artists) and the Music catalog (/admin/music): releases with their tracks and
-- artist credits, plus catalog figures for the dashboard.
-- Writes public.tartist, tartist_localized, tartistrolelink, trelease, ttrack and ttrackartist the way the current
-- kreyolmusic.com admin does, so both admins and the public site keep working:
--   status 'ac' = live (the public site shows only these), 'pe' = pending, 're' = removed; artists can also be
--   'in' (inactive). A release is featured while today is between its featuring start and end dates.
-- Requires 012_admin.sql. Additive only: new functions in the "fans" schema. Saving needs the Artists section
-- (artists) or the Music section (releases, tracks, credits), checked in the functions.
-- Rollback: database/fans/018_admin_music.down.sql

begin;

-- One word for a catalog status: live, pending, offline or removed.
create or replace function fans.fn_public_admin_catalog_state(p_status text)
returns text language sql immutable set search_path = '' as $$
    select case lower(btrim(coalesce(p_status, '')))
        when 'ac' then 'live' when 'pe' then 'pending' when 're' then 'removed' else 'offline' end;
$$;

-- ---------------------------------------------------------------- Artists

create or replace function fans.fn_public_admin_artist_roles()
returns table (role_id bigint, title text, is_staff boolean)
language sql stable security definer set search_path = '' as $$
    select r.ar_id, btrim(coalesce(r.ar_title, r.ar_key))::text, coalesce(r.ar_is_staff, false)
    from public.tartistrole r where r.ar_status = 'active'
    order by coalesce(r.ar_is_staff, false), r.ar_order nulls last, 2;
$$;

-- Whether an artist matches a dashboard flag.
create or replace function fans.fn_public_admin_artist_flag(p_flag text, p_artist_id integer)
returns boolean language sql stable set search_path = '' as $$
    select case p_flag
        when 'no_photo' then exists (select from public.tartist a where a.artist_id = p_artist_id
                                     and nullif(btrim(a.artist_img_url), '') is null)
        when 'no_bio' then not exists (select from public.tartist_localized l where l.artist_id = p_artist_id
                                       and nullif(btrim(l.al_description), '') is not null)
                       and exists (select from public.tartist a where a.artist_id = p_artist_id
                                   and nullif(btrim(a.artist_desc), '') is null)
        when 'no_tracks' then not exists (select from public.ttrackartist x where x.artist_id = p_artist_id)
        when 'no_links' then exists (select from public.tartist a where a.artist_id = p_artist_id
                                     and coalesce(nullif(btrim(a.artist_spotify_url), ''), nullif(btrim(a.artist_youtube_url), ''),
                                                  nullif(btrim(a.artist_instagram_url), ''), nullif(btrim(a.artist_facebook_url), ''),
                                                  nullif(btrim(a.artist_tiktok_url), ''), nullif(btrim(a.artist_x_url), ''),
                                                  nullif(btrim(a.artist_website_url), ''), nullif(btrim(a.artist_applepodcast_url), '')) is null)
        else false end;
$$;

-- Artists for the admin list, by name, with the total for paging.
-- p_site_id: null or -1 = every culture. p_role_id: null = every role. p_flag: null, no_photo, no_bio, no_tracks, no_links.
create or replace function fans.fn_public_admin_artist_list(p_state text, p_site_id integer, p_role_id bigint, p_pattern text,
    p_flag text, p_limit integer, p_offset integer)
returns table (artist_id integer, site_id integer, site_name text, name text, img_url text, role_title text, state text,
               artist_position text, track_count bigint, release_count bigint, bio_langs text[], link_count integer, total bigint)
language sql stable security definer set search_path = '' as $$
    select a.artist_id::integer, coalesce(a.site_id, 0)::integer, coalesce(btrim(s.site_name), 'General')::text,
           btrim(a.artist_name)::text, nullif(btrim(a.artist_img_url), '')::text, r.title::text,
           fans.fn_public_admin_catalog_state(a.artist_status), nullif(btrim(a.artist_position), '')::text,
           (select count(distinct x.track_id) from public.ttrackartist x where x.artist_id = a.artist_id),
           (select count(distinct t.release_id) from public.ttrackartist x join public.ttrack t on t.track_id = x.track_id
            where x.artist_id = a.artist_id),
           (select coalesce(array_agg(distinct l.al_lang order by l.al_lang), '{}')::text[] from public.tartist_localized l
            where l.artist_id = a.artist_id and nullif(btrim(l.al_description), '') is not null),
           (select count(*) from unnest(array[a.artist_spotify_url, a.artist_youtube_url, a.artist_instagram_url,
                a.artist_facebook_url, a.artist_tiktok_url, a.artist_x_url, a.artist_website_url, a.artist_applepodcast_url]) u
            where nullif(btrim(u), '') is not null)::integer,
           count(*) over ()
    from public.tartist a
    left join public.tsite s on s.site_id = a.site_id
    left join lateral (
        select btrim(coalesce(ro.ar_title, ro.ar_key)) as title, ro.ar_id from public.tartistrolelink l
        join public.tartistrole ro on ro.ar_id = l.ar_id
        where l.artist_id = a.artist_id and l.arlink_status = 'active'
        order by coalesce(l.arlink_is_primary, false) desc, l.arlink_id limit 1) r on true
    where nullif(btrim(a.artist_name), '') is not null
      and (p_state is null or fans.fn_public_admin_catalog_state(a.artist_status) = p_state)
      and (p_site_id is null or p_site_id = -1 or coalesce(a.site_id, 0) = p_site_id)
      and (p_role_id is null or r.ar_id = p_role_id)
      and (p_pattern is null or a.artist_name ilike p_pattern)
      and (p_flag is null or fans.fn_public_admin_artist_flag(p_flag, a.artist_id))
    order by upper(btrim(a.artist_name)), a.artist_id
    limit greatest(p_limit, 0) offset greatest(p_offset, 0);
$$;

create or replace function fans.fn_public_admin_artist_counts()
returns table (state text, artist_count bigint)
language sql stable security definer set search_path = '' as $$
    select fans.fn_public_admin_catalog_state(a.artist_status), count(*) from public.tartist a
    where nullif(btrim(a.artist_name), '') is not null group by 1;
$$;

-- Active artists for the credit picker.
create or replace function fans.fn_public_admin_artist_options()
returns table (artist_id integer, name text)
language sql stable security definer set search_path = '' as $$
    select a.artist_id::integer, btrim(a.artist_name)::text from public.tartist a
    where nullif(btrim(a.artist_name), '') is not null and lower(coalesce(a.artist_status, '')) <> 're'
    order by upper(btrim(a.artist_name));
$$;

-- One artist for the editor, with the biography in p_lang (else in its original language).
create or replace function fans.fn_public_admin_artist_item(p_artist_id integer, p_lang text)
returns table (artist_id integer, site_id integer, name text, img_url text, role_id bigint, state text, status text,
               artist_position text, is_solo boolean, collaborating boolean, action_url text, spotify_url text, youtube_url text,
               applepodcast_url text, instagram_url text, facebook_url text, tiktok_url text, x_url text, website_url text,
               lang text, bio text, original_lang text, langs text[], legacy_bio text, track_count bigint)
language sql stable security definer set search_path = '' as $$
    select a.artist_id::integer, coalesce(a.site_id, 0)::integer, btrim(a.artist_name)::text,
           nullif(btrim(a.artist_img_url), '')::text,
           (select l.ar_id from public.tartistrolelink l where l.artist_id = a.artist_id and l.arlink_status = 'active'
            order by coalesce(l.arlink_is_primary, false) desc, l.arlink_id limit 1),
           fans.fn_public_admin_catalog_state(a.artist_status), lower(btrim(coalesce(a.artist_status, '')))::text,
           nullif(btrim(a.artist_position), '')::text, coalesce(a.artist_is_solo, false), coalesce(a.artist_collaborating, false),
           nullif(btrim(a.artist_action_url), '')::text, nullif(btrim(a.artist_spotify_url), '')::text,
           nullif(btrim(a.artist_youtube_url), '')::text, nullif(btrim(a.artist_applepodcast_url), '')::text,
           nullif(btrim(a.artist_instagram_url), '')::text, nullif(btrim(a.artist_facebook_url), '')::text,
           nullif(btrim(a.artist_tiktok_url), '')::text, nullif(btrim(a.artist_x_url), '')::text,
           nullif(btrim(a.artist_website_url), '')::text,
           b.al_lang::text, b.al_description::text, o.al_lang::text,
           (select coalesce(array_agg(distinct l.al_lang order by l.al_lang), '{}')::text[] from public.tartist_localized l
            where l.artist_id = a.artist_id and nullif(btrim(l.al_description), '') is not null),
           nullif(btrim(a.artist_desc), '')::text,
           (select count(distinct x.track_id) from public.ttrackartist x where x.artist_id = a.artist_id)
    from public.tartist a
    left join lateral (
        select x.al_lang from public.tartist_localized x where x.artist_id = a.artist_id
        order by coalesce(x.is_original_version, false) desc, (x.al_lang = 'en') desc, x.al_id limit 1) o on true
    left join lateral (
        select x.al_lang, x.al_description from public.tartist_localized x where x.artist_id = a.artist_id
        order by (x.al_lang = p_lang) desc, (x.al_lang = o.al_lang) desc, x.al_id limit 1) b on true
    where a.artist_id = p_artist_id;
$$;

-- Creates (p_artist_id null) or updates an artist and the biography in p_lang.
-- p_status: ac (live), pe (pending), in (inactive) or re (removed).
-- p_set_media: false keeps the current photo; true sets it to p_img_url (null removes it).
-- p_refresh_translations: when the original biography changes, drop the other languages so they are translated again.
-- Returns the artist id and 'ok', or null and 'not_allowed' / 'not_found' / 'invalid'.
create or replace function fans.fn_public_admin_artist_save(p_actor_id uuid, p_artist_id integer, p_site_id integer,
    p_name text, p_role_id bigint, p_status text, p_position text, p_is_solo boolean, p_collaborating boolean,
    p_lang text, p_bio text, p_refresh_translations boolean, p_action_url text, p_spotify_url text, p_youtube_url text,
    p_applepodcast_url text, p_instagram_url text, p_facebook_url text, p_tiktok_url text, p_x_url text,
    p_website_url text, p_set_media boolean, p_img_url text, p_now timestamptz)
returns table (artist_id integer, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id integer := p_artist_id;
    v_role_key text;
    v_original text;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'artists') then
        return query select null::integer, 'not_allowed'::text; return;
    end if;
    select btrim(r.ar_key, E' \t\r\n') into v_role_key from public.tartistrole r where r.ar_id = p_role_id and r.ar_status = 'active';
    if nullif(btrim(p_name), '') is null or length(p_name) > 150 or v_role_key is null
       or p_status not in ('ac', 'pe', 'in', 're')
       or p_lang not in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')
       or (coalesce(p_site_id, 0) <> 0 and not exists (select from public.tsite s where s.site_id = p_site_id)) then
        return query select null::integer, 'invalid'::text; return;
    end if;

    if v_id is null then
        insert into public.tartist (site_id, artist_name, artist_created_at, created_at, artist_is_solo, artist_img_url,
                                    artist_type, artist_status, artist_position, artist_collaborating, artist_action_url,
                                    artist_spotify_url, artist_youtube_url, artist_applepodcast_url, artist_instagram_url,
                                    artist_facebook_url, artist_tiktok_url, artist_x_url, artist_website_url)
        values (coalesce(p_site_id, 0), btrim(p_name), p_now, p_now at time zone 'utc', coalesce(p_is_solo, false),
                case when p_set_media then p_img_url end, v_role_key, p_status, nullif(btrim(p_position), ''),
                coalesce(p_collaborating, false), nullif(btrim(p_action_url), ''), nullif(btrim(p_spotify_url), ''),
                nullif(btrim(p_youtube_url), ''), nullif(btrim(p_applepodcast_url), ''), nullif(btrim(p_instagram_url), ''),
                nullif(btrim(p_facebook_url), ''), nullif(btrim(p_tiktok_url), ''), nullif(btrim(p_x_url), ''),
                nullif(btrim(p_website_url), ''))
        returning tartist.artist_id into v_id;
    else
        update public.tartist a set
            site_id = coalesce(p_site_id, 0), artist_name = btrim(p_name), artist_is_solo = coalesce(p_is_solo, false),
            artist_img_url = case when p_set_media then p_img_url else a.artist_img_url end,
            artist_type = v_role_key, artist_status = p_status, artist_position = nullif(btrim(p_position), ''),
            artist_collaborating = coalesce(p_collaborating, false), artist_action_url = nullif(btrim(p_action_url), ''),
            artist_spotify_url = nullif(btrim(p_spotify_url), ''), artist_youtube_url = nullif(btrim(p_youtube_url), ''),
            artist_applepodcast_url = nullif(btrim(p_applepodcast_url), ''),
            artist_instagram_url = nullif(btrim(p_instagram_url), ''), artist_facebook_url = nullif(btrim(p_facebook_url), ''),
            artist_tiktok_url = nullif(btrim(p_tiktok_url), ''), artist_x_url = nullif(btrim(p_x_url), ''),
            artist_website_url = nullif(btrim(p_website_url), '')
        where a.artist_id = v_id;
        if not found then return query select null::integer, 'not_found'::text; return; end if;
    end if;

    -- The role: update the artist's main role link, or add one.
    update public.tartistrolelink l set ar_id = p_role_id, arlink_status = 'active', arlink_is_primary = true
    where l.arlink_id = (select x.arlink_id from public.tartistrolelink x where x.artist_id = v_id
                         order by (x.arlink_status = 'active') desc, coalesce(x.arlink_is_primary, false) desc, x.arlink_id limit 1);
    if not found then
        insert into public.tartistrolelink (artist_id, ar_id, arlink_status, arlink_is_primary, created_at)
        values (v_id, p_role_id, 'active', true, p_now);
    end if;

    -- The biography in p_lang.
    select x.al_lang into v_original from public.tartist_localized x where x.artist_id = v_id
    order by coalesce(x.is_original_version, false) desc, (x.al_lang = 'en') desc, x.al_id limit 1;
    if nullif(btrim(coalesce(p_bio, '')), '') is not null then
        update public.tartist_localized x set al_description = btrim(p_bio) where x.artist_id = v_id and x.al_lang = p_lang;
        if not found then
            insert into public.tartist_localized (artist_id, al_lang, al_description, is_original_version, created_at)
            values (v_id, p_lang, btrim(p_bio), v_original is null, p_now);
        end if;
        if p_refresh_translations and (v_original is null or v_original = p_lang) then
            delete from public.tartist_localized x where x.artist_id = v_id and x.al_lang <> p_lang;
        end if;
    else
        delete from public.tartist_localized x where x.artist_id = v_id and x.al_lang = p_lang;
    end if;
    return query select v_id, 'ok'::text;
end $$;

-- ---------------------------------------------------------------- Music catalog

create or replace function fans.fn_public_admin_label_options()
returns table (label_id integer, name text, release_count bigint)
language sql stable security definer set search_path = '' as $$
    select l.label_id::integer, btrim(l.label_name)::text,
           (select count(*) from public.trelease r where r.label_id = l.label_id)
    from public.tlabel l where l.label_status = 'ac'
    order by l.label_order nulls last, 2;
$$;

-- Whether a release matches a dashboard flag.
create or replace function fans.fn_public_admin_release_flag(p_flag text, p_release_id bigint, p_today date)
returns boolean language sql stable set search_path = '' as $$
    select case p_flag
        when 'featured' then exists (select from public.trelease r where r.release_id = p_release_id
                                     and r.release_featuring_start_date <= p_today and r.release_featuring_end_date >= p_today)
        when 'no_cover' then exists (select from public.trelease r where r.release_id = p_release_id
                                     and nullif(btrim(r.release_cover_url), '') is null)
        when 'no_tracks' then not exists (select from public.ttrack t where t.release_id = p_release_id and t.track_status <> 're')
        when 'uncredited' then exists (select from public.ttrack t where t.release_id = p_release_id and t.track_status <> 're'
                                       and not exists (select from public.ttrackartist x where x.track_id = t.track_id))
        when 'no_links' then exists (select from public.ttrack t where t.release_id = p_release_id and t.track_status <> 're'
                                     and nullif(btrim(t.track_external_platform_url1), '') is null)
        else false end;
$$;

-- Releases for the admin list, newest release date first, with the total for paging.
-- p_label_id: null = every label. p_flag: null, featured, no_cover, no_tracks, uncredited, no_links.
-- p_pattern matches the release title, its track titles and its credited artists.
create or replace function fans.fn_public_admin_release_list(p_state text, p_label_id integer, p_pattern text, p_flag text,
    p_today date, p_limit integer, p_offset integer)
returns table (release_id bigint, title text, release_type text, label_id integer, label_name text, release_date date,
               state text, cover_url text, featured boolean, featuring_start date, featuring_end date, track_count bigint,
               uncredited_count bigint, artists text, total bigint)
language sql stable security definer set search_path = '' as $$
    select r.release_id::bigint, btrim(r.release_title)::text, coalesce(lower(r.release_type), 'album')::text,
           r.label_id::integer, btrim(l.label_name)::text, r.release_date,
           fans.fn_public_admin_catalog_state(r.release_status), nullif(btrim(r.release_cover_url), '')::text,
           coalesce(r.release_featuring_start_date <= p_today and r.release_featuring_end_date >= p_today, false),
           r.release_featuring_start_date, r.release_featuring_end_date,
           (select count(*) from public.ttrack t where t.release_id = r.release_id and t.track_status <> 're'),
           (select count(*) from public.ttrack t where t.release_id = r.release_id and t.track_status <> 're'
                and not exists (select from public.ttrackartist x where x.track_id = t.track_id)),
           (select string_agg(n, ', ' order by n) from (
                select distinct btrim(a.artist_name) as n from public.ttrack t
                join public.ttrackartist x on x.track_id = t.track_id
                join public.tartist a on a.artist_id = x.artist_id
                where t.release_id = r.release_id and t.track_status <> 're' and not coalesce(x.is_featured, false)
                limit 4) z)::text,
           count(*) over ()
    from public.trelease r
    left join public.tlabel l on l.label_id = r.label_id
    where (p_state is null or fans.fn_public_admin_catalog_state(r.release_status) = p_state)
      and (p_label_id is null or r.label_id = p_label_id)
      and (p_pattern is null or r.release_title ilike p_pattern
           or exists (select from public.ttrack t where t.release_id = r.release_id and t.track_title ilike p_pattern)
           or exists (select from public.ttrack t join public.ttrackartist x on x.track_id = t.track_id
                      join public.tartist a on a.artist_id = x.artist_id
                      where t.release_id = r.release_id and a.artist_name ilike p_pattern))
      and (p_flag is null or fans.fn_public_admin_release_flag(p_flag, r.release_id, p_today))
    order by r.release_date desc nulls last, r.release_id desc
    limit greatest(p_limit, 0) offset greatest(p_offset, 0);
$$;

create or replace function fans.fn_public_admin_release_counts()
returns table (state text, release_count bigint)
language sql stable security definer set search_path = '' as $$
    select fans.fn_public_admin_catalog_state(r.release_status), count(*) from public.trelease r group by 1;
$$;

create or replace function fans.fn_public_admin_release_item(p_release_id bigint)
returns table (release_id bigint, title text, release_type text, label_id integer, release_date date, description text,
               cover_url text, listen_url text, state text, featuring_start date, featuring_end date)
language sql stable security definer set search_path = '' as $$
    select r.release_id::bigint, btrim(r.release_title)::text, coalesce(lower(r.release_type), 'album')::text,
           r.label_id::integer, r.release_date, r.release_desc::text, nullif(btrim(r.release_cover_url), '')::text,
           nullif(btrim(r.release_primary_url), '')::text, fans.fn_public_admin_catalog_state(r.release_status),
           r.release_featuring_start_date, r.release_featuring_end_date
    from public.trelease r where r.release_id = p_release_id;
$$;

-- A release's tracks (removed ones last) with their artist credits.
create or replace function fans.fn_public_admin_release_tracks(p_release_id bigint)
returns table (track_id integer, title text, duration_seconds integer, url text, state text,
               credit_artist_ids integer[], credit_names text[], credit_featured boolean[])
language sql stable security definer set search_path = '' as $$
    select t.track_id::integer, btrim(t.track_title)::text, t.track_duration_seconds,
           nullif(btrim(t.track_external_platform_url1), '')::text, fans.fn_public_admin_catalog_state(t.track_status),
           coalesce(array_agg(x.artist_id::integer order by x.ta_id) filter (where x.ta_id is not null), '{}'),
           coalesce(array_agg(coalesce(btrim(a.artist_name), '?')::text order by x.ta_id) filter (where x.ta_id is not null), '{}'),
           coalesce(array_agg(coalesce(x.is_featured, false) order by x.ta_id) filter (where x.ta_id is not null), '{}')
    from public.ttrack t
    left join public.ttrackartist x on x.track_id = t.track_id
    left join public.tartist a on a.artist_id = x.artist_id
    where t.release_id = p_release_id
    group by t.track_id
    order by (t.track_status = 're'), t.track_id;
$$;

-- Creates (p_release_id null) or updates a release.
-- p_status: ac (live), pe (pending) or re (removed). p_type: album, book or other.
-- p_set_cover: false keeps the current cover; true sets it to p_cover_url (null removes it).
-- Returns the release id and 'ok', or null and 'not_allowed' / 'not_found' / 'invalid'.
create or replace function fans.fn_public_admin_release_save(p_actor_id uuid, p_release_id bigint, p_label_id integer,
    p_title text, p_type text, p_date date, p_description text, p_listen_url text, p_status text,
    p_featuring_start date, p_featuring_end date, p_set_cover boolean, p_cover_url text, p_now timestamptz)
returns table (release_id bigint, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id bigint := p_release_id;
    v_site integer;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'music') then
        return query select null::bigint, 'not_allowed'::text; return;
    end if;
    select l.site_id into v_site from public.tlabel l where l.label_id = p_label_id;
    if v_site is null or nullif(btrim(p_title), '') is null or length(p_title) > 300
       or p_type not in ('album', 'book', 'other') or p_status not in ('ac', 'pe', 're')
       or (p_featuring_start is null) <> (p_featuring_end is null) or p_featuring_end < p_featuring_start then
        return query select null::bigint, 'invalid'::text; return;
    end if;

    if v_id is null then
        insert into public.trelease (site_id, release_status, release_type, release_title, release_desc, release_cover_url,
                                     release_date, created_at, label_id, release_primary_url,
                                     release_featuring_start_date, release_featuring_end_date)
        values (v_site, p_status, p_type, btrim(p_title), nullif(btrim(coalesce(p_description, '')), ''),
                case when p_set_cover then p_cover_url end, p_date, p_now, p_label_id, nullif(btrim(p_listen_url), ''),
                p_featuring_start, p_featuring_end)
        returning trelease.release_id into v_id;
    else
        update public.trelease r set
            site_id = v_site, label_id = p_label_id, release_status = p_status, release_type = p_type,
            release_title = btrim(p_title), release_desc = nullif(btrim(coalesce(p_description, '')), ''),
            release_cover_url = case when p_set_cover then p_cover_url else r.release_cover_url end,
            release_date = p_date, release_primary_url = nullif(btrim(p_listen_url), ''),
            release_featuring_start_date = p_featuring_start, release_featuring_end_date = p_featuring_end
        where r.release_id = v_id;
        if not found then return query select null::bigint, 'not_found'::text; return; end if;
    end if;
    return query select v_id, 'ok'::text;
end $$;

-- Creates (p_track_id null) or updates a track of a release. p_status: ac, pe or re.
create or replace function fans.fn_public_admin_track_save(p_actor_id uuid, p_release_id bigint, p_track_id integer,
    p_title text, p_duration_seconds integer, p_url text, p_status text, p_now timestamptz)
returns table (track_id integer, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id integer := p_track_id;
    v_site integer;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'music') then
        return query select null::integer, 'not_allowed'::text; return;
    end if;
    select r.site_id into v_site from public.trelease r where r.release_id = p_release_id;
    if v_site is null then return query select null::integer, 'not_found'::text; return; end if;
    if nullif(btrim(p_title), '') is null or length(p_title) > 300 or p_status not in ('ac', 'pe', 're')
       or p_duration_seconds < 0 or p_duration_seconds > 36000 then
        return query select null::integer, 'invalid'::text; return;
    end if;
    if v_id is null then
        insert into public.ttrack (release_id, site_id, track_title, track_duration_seconds, created_at,
                                   track_external_platform_url1, track_status)
        values (p_release_id, v_site, btrim(p_title), p_duration_seconds, p_now at time zone 'utc',
                nullif(btrim(p_url), ''), p_status)
        returning ttrack.track_id into v_id;
    else
        update public.ttrack t set track_title = btrim(p_title), track_duration_seconds = p_duration_seconds,
               track_external_platform_url1 = nullif(btrim(p_url), ''), track_status = p_status
        where t.track_id = v_id and t.release_id = p_release_id;
        if not found then return query select null::integer, 'not_found'::text; return; end if;
    end if;
    return query select v_id, 'ok'::text;
end $$;

-- Credits an artist on a track (p_action 'add'), marks the credit featured or not ('featured' / 'main'), or removes it.
create or replace function fans.fn_public_admin_track_credit(p_actor_id uuid, p_track_id integer, p_artist_id integer,
    p_action text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_can(p_actor_id, 'music') then return 'not_allowed'; end if;
    if not exists (select from public.ttrack t where t.track_id = p_track_id)
       or not exists (select from public.tartist a where a.artist_id = p_artist_id) then return 'not_found'; end if;
    if p_action = 'add' then
        if not exists (select from public.ttrackartist x where x.track_id = p_track_id and x.artist_id = p_artist_id) then
            insert into public.ttrackartist (track_id, artist_id, is_featured, created_at) values (p_track_id, p_artist_id, false, p_now);
        end if;
    elsif p_action in ('featured', 'main') then
        update public.ttrackartist x set is_featured = (p_action = 'featured')
        where x.track_id = p_track_id and x.artist_id = p_artist_id;
    elsif p_action = 'remove' then
        delete from public.ttrackartist x where x.track_id = p_track_id and x.artist_id = p_artist_id;
    else
        return 'invalid';
    end if;
    return 'ok';
end $$;

-- ---------------------------------------------------------------- Dashboard

create or replace function fans.fn_public_admin_catalog_health(p_today date)
returns table (releases_pending bigint, releases_live bigint, featured_now bigint, releases_no_cover bigint,
               releases_no_tracks bigint, tracks_uncredited bigint, tracks_no_link bigint, artists_live bigint,
               artists_pending bigint, artists_no_photo bigint, artists_no_bio bigint, artists_no_tracks bigint)
language sql stable security definer set search_path = '' as $$
    select
        (select count(*) from public.trelease r where r.release_status = 'pe'),
        (select count(*) from public.trelease r where r.release_status = 'ac'),
        (select count(*) from public.trelease r where r.release_status <> 're'
            and r.release_featuring_start_date <= p_today and r.release_featuring_end_date >= p_today),
        (select count(*) from public.trelease r where r.release_status <> 're' and nullif(btrim(r.release_cover_url), '') is null),
        (select count(*) from public.trelease r where r.release_status <> 're'
            and not exists (select from public.ttrack t where t.release_id = r.release_id and t.track_status <> 're')),
        (select count(*) from public.ttrack t join public.trelease r on r.release_id = t.release_id
         where t.track_status <> 're' and r.release_status <> 're'
           and not exists (select from public.ttrackartist x where x.track_id = t.track_id)),
        (select count(*) from public.ttrack t join public.trelease r on r.release_id = t.release_id
         where t.track_status <> 're' and r.release_status <> 're' and nullif(btrim(t.track_external_platform_url1), '') is null),
        (select count(*) from public.tartist a where a.artist_status = 'ac' and nullif(btrim(a.artist_name), '') is not null),
        (select count(*) from public.tartist a where a.artist_status = 'pe' and nullif(btrim(a.artist_name), '') is not null),
        (select count(*) from public.tartist a where a.artist_status = 'ac' and fans.fn_public_admin_artist_flag('no_photo', a.artist_id)),
        (select count(*) from public.tartist a where a.artist_status = 'ac' and fans.fn_public_admin_artist_flag('no_bio', a.artist_id)),
        (select count(*) from public.tartist a where a.artist_status = 'ac' and fans.fn_public_admin_artist_flag('no_tracks', a.artist_id));
$$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in (
            'fn_public_admin_catalog_state', 'fn_public_admin_artist_roles', 'fn_public_admin_artist_flag',
            'fn_public_admin_artist_list', 'fn_public_admin_artist_counts', 'fn_public_admin_artist_options',
            'fn_public_admin_artist_item', 'fn_public_admin_artist_save', 'fn_public_admin_label_options',
            'fn_public_admin_release_flag', 'fn_public_admin_release_list', 'fn_public_admin_release_counts',
            'fn_public_admin_release_item', 'fn_public_admin_release_tracks', 'fn_public_admin_release_save',
            'fn_public_admin_track_save', 'fn_public_admin_track_credit', 'fn_public_admin_catalog_health')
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
