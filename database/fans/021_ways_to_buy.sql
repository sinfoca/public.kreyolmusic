-- Kreyol Music business directory: the ways to buy. A business picks how customers buy from it (in person,
-- online shop, mobile app, booking, chat, delivery, video call, quote), one of them being its main way, so an
-- app or an online shop needs no address. Listings are free for now: an approved business stays listed.
-- Requires 008_business_map.sql and 020_member_events.sql. Additive only: new columns on fans.store, new functions,
-- and one changed rule (fn_public_market_is_listed no longer looks at the free period; the dates are still kept).
-- The site's previous version keeps working after this runs, so run it BEFORE deploying the new version.
-- Safe to run twice (run it again if 004_market.sql is ever run again).
-- Rollback: database/fans/021_ways_to_buy.down.sql

begin;

alter table fans.store
    add column if not exists ways             text[],
    add column if not exists main_way         text,
    add column if not exists visit_mode       text,                    -- place: at its address, travel: goes to the customer, both
    add column if not exists worldwide        boolean not null default true,
    add column if not exists serves           text[] not null default '{}',   -- country codes, when not worldwide
    add column if not exists app_store_url    text,
    add column if not exists google_play_url  text,
    add column if not exists delivery_url     text,
    add column if not exists delivery_url2    text,
    add column if not exists remote_url       text,
    add column if not exists instagram_url    text,
    add column if not exists facebook_url     text,
    add column if not exists hours            text,                    -- "Saturdays, 8 to 2", in the owner's words
    add column if not exists pin_placed       boolean not null default false;  -- the owner put the map pin there

-- Businesses listed before: their ways come from the details they gave. A website is an online shop for a
-- business of the Shops category (1); for the others it stays a plain website link.
update fans.store s set ways = w.ways, main_way = w.ways[1],
    visit_mode = case when 'visit' = any (w.ways) then 'place' end
from (
    select x.store_id, case when cardinality(x.found) > 0 then x.found else array['quote'] end as ways
    from (
        select t.store_id, array_remove(array[
            case when t.booking_url is not null then 'book' end,
            case when t.shop_url is not null and coalesce(t.category_id, 1) = 1 then 'online' end,
            case when t.whatsapp is not null then 'chat' end,
            case when coalesce(btrim(t.address), '') <> '' then 'visit' end
        ], null) as found
        from fans.store t where t.ways is null) x) w
where w.store_id = s.store_id and s.ways is null;

alter table fans.store alter column ways set default array['quote'];
alter table fans.store alter column ways set not null;
alter table fans.store alter column main_way set default 'quote';
alter table fans.store alter column main_way set not null;

do $$
begin
    if not exists (select from pg_constraint where conname = 'store_ways') then
        alter table fans.store add constraint store_ways check (
            cardinality(ways) > 0
            and ways <@ array['visit', 'online', 'app', 'book', 'chat', 'delivery', 'remote', 'quote']::text[]
            and main_way = any (ways)
            and (visit_mode is null or visit_mode in ('place', 'travel', 'both'))
            and cardinality(serves) <= 250);
    end if;
    if not exists (select from pg_constraint where conname = 'store_hours') then
        alter table fans.store add constraint store_hours check (length(hours) <= 120);
    end if;
    if not exists (select from pg_constraint where conname = 'store_way_links') then
        alter table fans.store add constraint store_way_links check (
            (app_store_url is null or (app_store_url ~ '^https://apps\.apple\.com/' and length(app_store_url) <= 500))
            and (google_play_url is null or (google_play_url ~ '^https://play\.google\.com/' and length(google_play_url) <= 500))
            and (delivery_url is null or (delivery_url ~ '^https://[^\s/$.?#][^\s]*$' and length(delivery_url) <= 500))
            and (delivery_url2 is null or (delivery_url2 ~ '^https://[^\s/$.?#][^\s]*$' and length(delivery_url2) <= 500))
            and (remote_url is null or (remote_url ~ '^https://[^\s/$.?#][^\s]*$' and length(remote_url) <= 500))
            and (instagram_url is null or (instagram_url ~ '^https://www\.instagram\.com/' and length(instagram_url) <= 500))
            and (facebook_url is null or (facebook_url ~ '^https://www\.facebook\.com/' and length(facebook_url) <= 500)));
    end if;
end $$;
create index if not exists store_ways_idx on fans.store using gin (ways);

-- A business is listed as soon as an admin approves it, for free. The free period and paid time are kept in
-- the table but no longer hide anything.
create or replace function fans.fn_public_market_is_listed(p_status text, p_trial_ends_at timestamptz,
    p_paid_until timestamptz, p_now timestamptz)
returns boolean language sql immutable security definer set search_path = '' as $$
    select p_status = 'active';
$$;

-- Whether a business sells in a country: it is there, or it sells at a distance (online shop, app, video call)
-- worldwide or to that country.
create or replace function fans.fn_public_market_sells_in(p_store fans.store, p_country_code text)
returns boolean language sql immutable set search_path = '' as $$
    select p_country_code is null or coalesce(p_store.country_code = p_country_code, false)
        or (p_store.ways && array['online', 'app', 'remote']::text[]
            and (p_store.worldwide or p_country_code = any (p_store.serves)));
$$;

-- The one link behind the main way to buy, for the button on a business's card; null when the main way has
-- several links or none (the card then opens the business's page).
create or replace function fans.fn_public_market_main_link(p_store fans.store)
returns text language sql immutable set search_path = '' as $$
    select case when cardinality(l.links) = 1 then l.links[1] end
    from (select array_remove(case p_store.main_way
        when 'online' then array[case when p_store.shop_url is not null then 'website' end]
        when 'app' then array[case when p_store.app_store_url is not null then 'appstore' end,
                              case when p_store.google_play_url is not null then 'googleplay' end]
        when 'book' then array[case when p_store.booking_url is not null then 'booking' end]
        when 'chat' then array[case when p_store.whatsapp is not null then 'whatsapp' end,
                               case when p_store.instagram_url is not null then 'instagram' end,
                               case when p_store.facebook_url is not null then 'facebook' end]
        when 'delivery' then array[case when p_store.delivery_url is not null then 'delivery' end,
                                   case when p_store.delivery_url2 is not null then 'delivery2' end]
        when 'remote' then array[case when p_store.remote_url is not null then 'remote' end]
        else '{}'::text[] end, null) as links) l;
$$;

-- Listed businesses, newest first, with the total for paging: the filters of
-- fn_public_market_business_search_city plus a way to buy. A country also finds the businesses that sell there
-- at a distance; a city finds only the ones located in it.
create or replace function fans.fn_public_market_business_search_way(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_way text, p_pattern text, p_now timestamptz,
    p_limit integer, p_offset integer)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz,
    category_id integer, subcategory_id integer, country_code text, city text, total_count bigint,
    ways text[], main_way text, visit_mode text, worldwide boolean, serves text[], main_link text, hours text)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at,
           s.category_id, s.subcategory_id, s.country_code, s.city, count(*) over (),
           s.ways, s.main_way, s.visit_mode, s.worldwide, s.serves, fans.fn_public_market_main_link(s), s.hours
    from fans.store s
    where fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
      and (p_category_id is null or s.category_id = p_category_id)
      and (p_subcategory_id is null or s.subcategory_id = p_subcategory_id)
      and fans.fn_public_market_sells_in(s, p_country_code)
      and (p_city is null or (lower(btrim(s.city)) = lower(btrim(p_city)) and s.country_code = p_country_code))
      and (p_way is null or p_way = any (s.ways))
      and (coalesce(p_pattern, '') = '' or s.name ilike p_pattern or s.tagline ilike p_pattern
           or s.description ilike p_pattern or s.city ilike p_pattern)
    order by s.approved_at desc, s.store_id desc
    limit greatest(least(p_limit, 200), 0) offset greatest(p_offset, 0);
$$;

-- Listed businesses with a pin, with the same filters, for the map (at most 2000). Here a country finds only
-- the businesses located in it.
create or replace function fans.fn_public_market_business_map_way(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_way text, p_pattern text, p_now timestamptz)
returns table (store_id bigint, name text, category_id integer, subcategory_id integer, country_code text,
    city text, latitude double precision, longitude double precision)
language sql stable security definer set search_path = '' as $$
    select m.* from fans.fn_public_market_business_map(p_site_id, p_category_id, p_subcategory_id, p_country_code,
        p_city, p_pattern, p_now) m
    join fans.store s on s.store_id = m.store_id
    where p_way is null or p_way = any (s.ways)
    order by s.approved_at desc, s.store_id desc;
$$;

-- One business with everything about it: fn_public_market_business_item plus its ways to buy.
create or replace function fans.fn_public_market_business_detail(p_store_id bigint, p_now timestamptz)
returns table (store_id bigint, member_id uuid, site_id integer, name text, tagline text, description text,
    shop_url text, has_logo boolean, status text, monthly_price_cents integer, created_at timestamptz,
    updated_at timestamptz, approved_at timestamptz, trial_ends_at timestamptz, paid_until timestamptz,
    is_listed boolean, click_count bigint, category_id integer, subcategory_id integer, country_code text,
    city text, address text, phone text, whatsapp text, email text, booking_url text, menu_url text, video_url text,
    ways text[], main_way text, visit_mode text, worldwide boolean, serves text[], app_store_url text,
    google_play_url text, delivery_url text, delivery_url2 text, remote_url text, instagram_url text, facebook_url text,
    hours text, pin_placed boolean)
language sql stable security definer set search_path = '' as $$
    select i.*, s.ways, s.main_way, s.visit_mode, s.worldwide, s.serves, s.app_store_url, s.google_play_url,
           s.delivery_url, s.delivery_url2, s.remote_url, s.instagram_url, s.facebook_url, s.hours, s.pin_placed
    from fans.fn_public_market_business_item(p_store_id, p_now) i join fans.store s on s.store_id = i.store_id;
$$;

-- An owner's businesses, newest first.
create or replace function fans.fn_public_market_business_mine_detail(p_member_id uuid, p_now timestamptz)
returns table (store_id bigint, member_id uuid, site_id integer, name text, tagline text, description text,
    shop_url text, has_logo boolean, status text, monthly_price_cents integer, created_at timestamptz,
    updated_at timestamptz, approved_at timestamptz, trial_ends_at timestamptz, paid_until timestamptz,
    is_listed boolean, click_count bigint, category_id integer, subcategory_id integer, country_code text,
    city text, address text, phone text, whatsapp text, email text, booking_url text, menu_url text, video_url text,
    ways text[], main_way text, visit_mode text, worldwide boolean, serves text[], app_store_url text,
    google_play_url text, delivery_url text, delivery_url2 text, remote_url text, instagram_url text, facebook_url text,
    hours text, pin_placed boolean)
language sql stable security definer set search_path = '' as $$
    select d.* from fans.store s, fans.fn_public_market_business_detail(s.store_id, p_now) d
    where s.member_id = p_member_id order by s.store_id desc;
$$;

-- Creates a business (p_store_id null) or updates one the member owns, with its ways to buy, in one step.
-- The rest is fn_public_market_business_save. Returns the id, or null as that function does.
create or replace function fans.fn_public_market_business_save_ways(p_store_id bigint, p_member_id uuid, p_site_id integer,
    p_category_id integer, p_subcategory_id integer, p_name text, p_tagline text, p_description text,
    p_country_code text, p_city text, p_address text, p_shop_url text, p_phone text, p_whatsapp text, p_email text,
    p_booking_url text, p_menu_url text, p_video_url text, p_logo bytea, p_logo_type text, p_remove_logo boolean,
    p_ways text[], p_main_way text, p_visit_mode text, p_worldwide boolean, p_serves text[], p_app_store_url text,
    p_google_play_url text, p_delivery_url text, p_delivery_url2 text, p_remote_url text, p_instagram_url text,
    p_facebook_url text, p_hours text, p_now timestamptz)
returns bigint language plpgsql security definer set search_path = '' as $$
declare v_id bigint;
begin
    v_id := fans.fn_public_market_business_save(p_store_id, p_member_id, p_site_id, p_category_id, p_subcategory_id,
        p_name, p_tagline, p_description, p_country_code, p_city, p_address, p_shop_url, p_phone, p_whatsapp, p_email,
        p_booking_url, p_menu_url, p_video_url, p_logo, p_logo_type, p_remove_logo, p_now);
    if v_id is null then return null; end if;
    update fans.store set ways = p_ways, main_way = p_main_way, visit_mode = p_visit_mode, worldwide = p_worldwide,
        serves = p_serves, app_store_url = p_app_store_url, google_play_url = p_google_play_url,
        delivery_url = p_delivery_url, delivery_url2 = p_delivery_url2, remote_url = p_remote_url,
        instagram_url = p_instagram_url, facebook_url = p_facebook_url, hours = p_hours
    where store_id = v_id and member_id = p_member_id;
    return v_id;
end $$;

-- Sets (nulls clear) the map pin of a business the member owns, and whether the owner placed it by hand:
-- directions then go to the pin, since a market stall's address often can't be searched.
create or replace function fans.fn_public_market_business_set_pin(p_store_id bigint, p_member_id uuid,
    p_latitude double precision, p_longitude double precision, p_placed boolean)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_market_business_set_location(p_store_id, p_member_id, p_latitude, p_longitude) then return false; end if;
    update fans.store set pin_placed = p_placed and p_latitude is not null
    where store_id = p_store_id and member_id = p_member_id;
    return true;
end $$;

-- Counts a visitor using one of a listed business's buttons and returns that detail, or null when the
-- business isn't listed or didn't give it.
create or replace function fans.fn_public_market_business_open(p_store_id bigint, p_action text, p_lang text,
    p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v text;
begin
    select case p_action
               when 'website' then s.shop_url when 'phone' then s.phone when 'whatsapp' then s.whatsapp
               when 'email' then s.email when 'booking' then s.booking_url when 'menu' then s.menu_url
               when 'appstore' then s.app_store_url when 'googleplay' then s.google_play_url
               when 'delivery' then s.delivery_url when 'delivery2' then s.delivery_url2 when 'remote' then s.remote_url
               when 'instagram' then s.instagram_url when 'facebook' then s.facebook_url
               when 'address' then case when 'visit' = any (s.ways) and s.visit_mode in ('place', 'both')
                       and coalesce(s.address, s.city) is not null then
                       case when s.pin_placed and s.latitude is not null then s.latitude || ',' || s.longitude
                            else concat_ws(', ', s.address, s.city, s.country_code) end end
           end
    into v
    from fans.store s
    where s.store_id = p_store_id and fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now);
    if v is not null and v <> '' then
        insert into fans.store_click (store_id, lang, action, clicked_at) values (p_store_id, p_lang, p_action, p_now);
        return v;
    end if;
    return null;
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_market_is_listed', 'fn_public_market_sells_in',
            'fn_public_market_main_link', 'fn_public_market_business_search_way', 'fn_public_market_business_map_way',
            'fn_public_market_business_detail', 'fn_public_market_business_mine_detail',
            'fn_public_market_business_save_ways', 'fn_public_market_business_open', 'fn_public_market_business_set_pin')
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
