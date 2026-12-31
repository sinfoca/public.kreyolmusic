-- Kreyol Music credits: one balance per fan, spent on extra ways to buy, photos and video on a listing, and on
-- promotions (first in a category, top of the events page, weekly email, homepage). Packs are sold in US dollars.
-- Credits are OFF until an owner switches them on at /admin/credits: until then every listing keeps everything for free.
-- Switching on gives every listed business 30 free days, and every active fan their welcome credits.
-- Requires 012_admin.sql, 020_member_events.sql, 021_ways_to_buy.sql and 029_alerts.sql. New tables and functions in the
-- "fans" schema; replaces fn_public_market_status_set, _business_search_way and _business_map_way with the same signatures,
-- so the site's previous version keeps working: run it BEFORE deploying the version that uses it.
-- Safe to run twice (run it again if 004 or 021 is ever run again). Rollback: database/fans/030_credits.down.sql

begin;

create table if not exists fans.credit_setting (
    only_row    boolean primary key default true check (only_row),
    enabled     boolean not null default false,
    welcome     integer not null default 10 check (welcome between 0 and 1000),
    updated_at  timestamptz,
    updated_by  uuid
);
insert into fans.credit_setting (only_row) values (true) on conflict do nothing;

-- What can be paid with credits. way, media and full are a month of a listing; full is also the most a listing costs.
-- The others are promotions: they last "days", and "slots" is how many can run at once (per category for featured).
create table if not exists fans.credit_service (
    code      text primary key check (code in ('way', 'media', 'full', 'featured', 'event', 'newsletter', 'home')),
    credits   integer not null check (credits between 1 and 100000),
    days      integer check (days between 1 and 365),
    slots     integer check (slots between 1 and 100),
    position  integer not null default 0
);
insert into fans.credit_service (code, credits, days, slots, position) values
    ('way', 5, null, null, 0), ('media', 5, null, null, 10), ('full', 30, null, null, 20),
    ('featured', 10, 7, 3, 30), ('event', 10, 7, 4, 40), ('newsletter', 15, null, 3, 50), ('home', 25, 7, 4, 60)
on conflict do nothing;

create table if not exists fans.credit_pack (
    pack_id    integer primary key,
    usd_cents  integer not null check (usd_cents between 100 and 1000000),
    credits    integer not null check (credits between 1 and 1000000)
);
insert into fans.credit_pack (pack_id, usd_cents, credits) values (1, 1000, 10), (2, 2500, 27), (3, 5000, 55), (4, 10000, 115)
on conflict do nothing;

create table if not exists fans.credit_account (
    member_id   uuid primary key references fans.member (member_id) on delete cascade,
    balance     integer not null default 0 check (balance >= 0),
    created_at  timestamptz not null
);

-- A pack being bought. Kept without the fan's id after they delete their account: it is a sale.
create table if not exists fans.credit_order (
    order_id     uuid primary key default gen_random_uuid(),
    member_id    uuid references fans.member (member_id) on delete set null,
    usd_cents    integer not null,
    credits      integer not null,
    status       text not null default 'new' check (status in ('new', 'paid')),
    payment_ref  text,
    created_at   timestamptz not null,
    paid_at      timestamptz
);
create index if not exists credit_order_member on fans.credit_order (member_id, created_at desc);

-- Every credit that came in or went out, with the balance after it.
create table if not exists fans.credit_entry (
    entry_id    bigint generated always as identity primary key,
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    delta       integer not null check (delta <> 0),
    balance     integer not null,
    kind        text not null check (kind in ('welcome', 'purchase', 'listing', 'promotion', 'admin')),
    service     text,                -- for a promotion: which one
    subject     text,                -- the business or event it was for, or an owner's note
    order_id    uuid references fans.credit_order (order_id),
    actor_id    uuid,                -- for kind admin: who
    created_at  timestamptz not null
);
create index if not exists credit_entry_member on fans.credit_entry (member_id, entry_id desc);
create unique index if not exists credit_entry_welcome on fans.credit_entry (member_id) where kind = 'welcome';
create unique index if not exists credit_entry_order on fans.credit_entry (order_id) where order_id is not null;

-- The month a listing has paid for: how many ways to buy next to its main one, and whether its photos and video show.
create table if not exists fans.credit_plan (
    store_id     bigint primary key references fans.store (store_id) on delete cascade,
    extras       integer not null default 0 check (extras >= 0),
    media        boolean not null default false,
    paid_until   timestamptz not null,
    reminded_for timestamptz         -- the paid_until the owner was last reminded about
);

create table if not exists fans.credit_promotion (
    promotion_id  bigint generated always as identity primary key,
    member_id     uuid references fans.member (member_id) on delete cascade,
    service       text not null references fans.credit_service (code),
    store_id      bigint references fans.store (store_id) on delete cascade,
    event_id      bigint,
    credits       integer not null,
    starts_at     timestamptz not null,
    ends_at       timestamptz not null,
    created_at    timestamptz not null,
    check (ends_at > starts_at),
    check ((service = 'event') = (event_id is not null) and (service = 'event') = (store_id is null))
);
create index if not exists credit_promotion_running on fans.credit_promotion (service, ends_at);

do $$
declare t text;
begin
    foreach t in array array['credit_setting', 'credit_service', 'credit_pack', 'credit_account', 'credit_order',
                             'credit_entry', 'credit_plan', 'credit_promotion'] loop
        execute format('alter table fans.%I enable row level security', t);
        execute format('revoke all on fans.%I from public', t);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on fans.%I from anon, authenticated', t);
        end if;
    end loop;
end $$;

-- ---- Internal ------------------------------------------------------------------------------------

create or replace function fans.credit_enabled() returns boolean
language sql stable security definer set search_path = '' as $$ select s.enabled from fans.credit_setting s $$;

-- A month of a listing, never more than "full".
create or replace function fans.credit_price(p_extras integer, p_media boolean) returns integer
language sql stable security definer set search_path = '' as $$
    select least(p_extras * max(s.credits) filter (where s.code = 'way')
                 + case when p_media then max(s.credits) filter (where s.code = 'media') else 0 end,
                 max(s.credits) filter (where s.code = 'full'))
    from fans.credit_service s
$$;

create or replace function fans.credit_wants_media(p_store fans.store) returns boolean
language sql stable security definer set search_path = '' as $$
    select p_store.video_url is not null or exists (select from fans.store_photo p where p.store_id = p_store.store_id)
$$;

-- The ways to buy visitors see: all of them while credits are off; else the main one and as many others as are paid for.
create or replace function fans.credit_shown_ways(p_store fans.store, p_now timestamptz) returns text[]
language sql stable security definer set search_path = '' as $$
    select case when not fans.credit_enabled() then p_store.ways else (
        select array_agg(w.way order by w.place) from (
            select u.way, u.place, count(*) filter (where u.way <> p_store.main_way) over (order by u.place) as nth
            from unnest(p_store.ways) with ordinality u (way, place)) w
        where w.way = p_store.main_way or w.nth <= coalesce(
            (select p.extras from fans.credit_plan p where p.store_id = p_store.store_id and p.paid_until > p_now), 0)) end
$$;

create or replace function fans.credit_shows_media(p_store_id bigint, p_now timestamptz) returns boolean
language sql stable security definer set search_path = '' as $$
    select not fans.credit_enabled()
        or exists (select from fans.credit_plan p where p.store_id = p_store_id and p.media and p.paid_until > p_now)
$$;

-- Opens an active fan's account, with their welcome credits the first time, and locks it. Null when there is none.
create or replace function fans.credit_open(p_member_id uuid, p_now timestamptz) returns integer
language plpgsql security definer set search_path = '' as $$
declare v_balance integer; v_welcome integer;
begin
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then return null; end if;
    insert into fans.credit_account (member_id, created_at) values (p_member_id, p_now) on conflict do nothing;
    select a.balance into v_balance from fans.credit_account a where a.member_id = p_member_id for update;
    select s.welcome into v_welcome from fans.credit_setting s where s.enabled and s.welcome > 0;
    if v_welcome is not null and not exists (select from fans.credit_entry e where e.member_id = p_member_id and e.kind = 'welcome') then
        v_balance := v_balance + v_welcome;
        update fans.credit_account set balance = v_balance where member_id = p_member_id;
        insert into fans.credit_entry (member_id, delta, balance, kind, created_at) values (p_member_id, v_welcome, v_balance, 'welcome', p_now);
    end if;
    return v_balance;
end $$;

-- Adds or takes credits. False, with nothing changed, when the balance is too low.
create or replace function fans.credit_move(p_member_id uuid, p_delta integer, p_kind text, p_service text, p_subject text,
    p_order_id uuid, p_actor_id uuid, p_now timestamptz) returns boolean
language plpgsql security definer set search_path = '' as $$
declare v_balance integer := fans.credit_open(p_member_id, p_now);
begin
    if v_balance is null or v_balance + p_delta < 0 then return false; end if;
    update fans.credit_account set balance = v_balance + p_delta where member_id = p_member_id;
    insert into fans.credit_entry (member_id, delta, balance, kind, service, subject, order_id, actor_id, created_at)
    values (p_member_id, p_delta, v_balance + p_delta, p_kind, p_service, left(p_subject, 200), p_order_id, p_actor_id, p_now);
    return true;
end $$;

-- Pays for what a listed business shows, when it isn't paid yet and there are enough credits: a new month, or the days
-- left of this month for something just added. Never charges twice for the same thing, so it can run at any time.
create or replace function fans.credit_settle(p_store_id bigint, p_now timestamptz) returns void
language plpgsql security definer set search_path = '' as $$
declare v_store fans.store; v_plan fans.credit_plan; v_extras integer; v_media boolean; v_price integer; v_days integer;
begin
    if not fans.credit_enabled() then return; end if;
    select s.* into v_store from fans.store s where s.store_id = p_store_id;
    if not found or fans.credit_open(v_store.member_id, p_now) is null then return; end if;
    -- Read again now that the owner's account is locked: only one charge at a time.
    select s.* into v_store from fans.store s where s.store_id = p_store_id;
    if not found or v_store.status <> 'active' then return; end if;
    v_extras := cardinality(v_store.ways) - 1;
    v_media := fans.credit_wants_media(v_store);
    select p.* into v_plan from fans.credit_plan p where p.store_id = p_store_id and p.paid_until > p_now;
    if found then
        if v_extras <= v_plan.extras and (v_plan.media or not v_media) then return; end if;
        v_extras := greatest(v_extras, v_plan.extras);
        v_media := v_media or v_plan.media;
        v_price := fans.credit_price(v_extras, v_media) - fans.credit_price(v_plan.extras, v_plan.media);
        v_days := least(ceil(extract(epoch from v_plan.paid_until - p_now) / 86400)::integer, 30);
        v_price := ceil(v_price * v_days / 30.0)::integer;
        if v_price > 0 and not fans.credit_move(v_store.member_id, -v_price, 'listing', null, v_store.name, null, null, p_now) then return; end if;
        update fans.credit_plan set extras = v_extras, media = v_media where store_id = p_store_id;
    else
        v_price := fans.credit_price(v_extras, v_media);
        if v_price = 0 or not fans.credit_move(v_store.member_id, -v_price, 'listing', null, v_store.name, null, null, p_now) then return; end if;
        insert into fans.credit_plan (store_id, extras, media, paid_until) values (p_store_id, v_extras, v_media, p_now + interval '30 days')
        on conflict (store_id) do update set extras = excluded.extras, media = excluded.media, paid_until = excluded.paid_until;
    end if;
end $$;

-- ---- The directory ---------------------------------------------------------------------------------

-- As in 004, and an approved business pays for what it shows.
create or replace function fans.fn_public_market_status_set(p_store_id bigint, p_status text, p_moderator_id uuid,
    p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    update fans.store set status = p_status, updated_at = p_now,
        approved_at = case when p_status = 'active' then coalesce(approved_at, p_now) else approved_at end,
        approved_by = case when p_status = 'active' and approved_at is null then p_moderator_id else approved_by end,
        trial_ends_at = case when p_status = 'active' then coalesce(trial_ends_at, p_now + interval '6 months') else trial_ends_at end
    where store_id = p_store_id;
    get diagnostics n = row_count;
    if n = 1 and p_status = 'active' then perform fans.credit_settle(p_store_id, p_now); end if;
    return n = 1;
end $$;

-- As in 021, with the ways that are paid for. In a category, featured businesses come first, taking turns every hour.
create or replace function fans.fn_public_market_business_search_way(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_way text, p_pattern text, p_now timestamptz,
    p_limit integer, p_offset integer)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz,
    category_id integer, subcategory_id integer, country_code text, city text, total_count bigint,
    ways text[], main_way text, visit_mode text, worldwide boolean, serves text[], main_link text, hours text)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at,
           s.category_id, s.subcategory_id, s.country_code, s.city, count(*) over (),
           w.ways, s.main_way, s.visit_mode, s.worldwide, s.serves, fans.fn_public_market_main_link(s), s.hours
    from fans.store s
    cross join lateral (select fans.credit_shown_ways(s, p_now) as ways) w
    where fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
      and (p_category_id is null or s.category_id = p_category_id)
      and (p_subcategory_id is null or s.subcategory_id = p_subcategory_id)
      and (p_country_code is null or coalesce(s.country_code = p_country_code, false)
           or (w.ways && array['online', 'app', 'remote']::text[] and (s.worldwide or p_country_code = any (s.serves))))
      and (p_city is null or (lower(btrim(s.city)) = lower(btrim(p_city)) and s.country_code = p_country_code))
      and (p_way is null or p_way = any (w.ways))
      and (coalesce(p_pattern, '') = '' or s.name ilike p_pattern or s.tagline ilike p_pattern
           or s.description ilike p_pattern or s.city ilike p_pattern)
    order by case when p_category_id is not null and fans.credit_enabled()
                  and exists (select from fans.credit_promotion p where p.service = 'featured' and p.store_id = s.store_id
                              and p.starts_at <= p_now and p.ends_at > p_now)
                  then md5(s.store_id || to_char(p_now, 'YYYYMMDDHH24')) end nulls last,
             s.approved_at desc, s.store_id desc
    limit greatest(least(p_limit, 200), 0) offset greatest(p_offset, 0);
$$;

-- As in 021, without the pin of a business whose "in person" way isn't paid for.
create or replace function fans.fn_public_market_business_map_way(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_way text, p_pattern text, p_now timestamptz)
returns table (store_id bigint, name text, category_id integer, subcategory_id integer, country_code text,
    city text, latitude double precision, longitude double precision)
language sql stable security definer set search_path = '' as $$
    select m.* from fans.fn_public_market_business_map(p_site_id, p_category_id, p_subcategory_id, p_country_code,
        p_city, p_pattern, p_now) m
    join fans.store s on s.store_id = m.store_id
    cross join lateral (select fans.credit_shown_ways(s, p_now) as ways) w
    where (p_way is null or p_way = any (w.ways))
      and ('visit' = any (w.ways) or not 'visit' = any (s.ways))
    order by s.approved_at desc, s.store_id desc;
$$;

-- What visitors see of one business.
create or replace function fans.fn_public_credit_shown(p_store_id bigint, p_now timestamptz)
returns table (ways text[], media boolean)
language sql stable security definer set search_path = '' as $$
    select fans.credit_shown_ways(s, p_now), fans.credit_shows_media(s.store_id, p_now)
    from fans.store s where s.store_id = p_store_id
$$;

-- ---- The fan's credits -------------------------------------------------------------------------------

create or replace function fans.fn_public_credit_enabled() returns boolean
language sql stable security definer set search_path = '' as $$ select fans.credit_enabled() $$;

create or replace function fans.fn_public_credit_service_list()
returns table (code text, credits integer, days integer)
language sql stable security definer set search_path = '' as $$
    select s.code, s.credits, s.days from fans.credit_service s order by s.position
$$;

create or replace function fans.fn_public_credit_pack_list()
returns table (pack_id integer, usd_cents integer, credits integer)
language sql stable security definer set search_path = '' as $$
    select p.pack_id, p.usd_cents, p.credits from fans.credit_pack p order by p.usd_cents, p.pack_id
$$;

-- The balance, after giving the welcome credits when they weren't given yet. Null when credits are off or the fan isn't active.
create or replace function fans.fn_public_credit_balance(p_member_id uuid, p_now timestamptz) returns integer
language sql volatile security definer set search_path = '' as $$
    select case when fans.credit_enabled() then fans.credit_open(p_member_id, p_now) end
$$;

create or replace function fans.fn_public_credit_entry_list(p_member_id uuid, p_limit integer)
returns table (delta integer, balance integer, kind text, service text, subject text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select e.delta, e.balance, e.kind, e.service, e.subject, e.created_at
    from fans.credit_entry e where e.member_id = p_member_id order by e.entry_id desc limit least(greatest(p_limit, 0), 500)
$$;

-- What each of a fan's businesses costs a month, until when it is paid, and whether something waits for credits.
create or replace function fans.fn_public_credit_listing_list(p_member_id uuid, p_now timestamptz)
returns table (store_id bigint, name text, status text, monthly integer, paid_until timestamptz, waiting boolean)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.name, s.status, fans.credit_price(cardinality(s.ways) - 1, w.media), p.paid_until,
           s.status = 'active' and (cardinality(s.ways) - 1 > coalesce(p.extras, 0) or (w.media and not coalesce(p.media, false)))
    from fans.store s
    cross join lateral (select fans.credit_wants_media(s) as media) w
    left join fans.credit_plan p on p.store_id = s.store_id and p.paid_until > p_now
    where s.member_id = p_member_id order by s.store_id desc
$$;

-- After a business was saved.
create or replace function fans.fn_public_credit_settle(p_store_id bigint, p_now timestamptz) returns void
language sql security definer set search_path = '' as $$ select fans.credit_settle(p_store_id, p_now) $$;

-- Every listing that has something to pay, the ones listed first going first. One that fails doesn't stop the others.
create or replace function fans.fn_public_credit_settle_all(p_member_id uuid, p_now timestamptz) returns integer
language plpgsql security definer set search_path = '' as $$
declare v_id bigint; v_failed integer := 0;
begin
    if not fans.credit_enabled() then return 0; end if;
    for v_id in
        select s.store_id from fans.store s
        cross join lateral (select fans.credit_wants_media(s) as media) w
        left join fans.credit_plan p on p.store_id = s.store_id and p.paid_until > p_now
        where s.status = 'active' and (p_member_id is null or s.member_id = p_member_id)
          and (cardinality(s.ways) - 1 > coalesce(p.extras, 0) or (w.media and not coalesce(p.media, false)))
        order by s.member_id, s.approved_at, s.store_id
    loop
        begin
            perform fans.credit_settle(v_id, p_now);
        exception when others then
            v_failed := v_failed + 1;
            raise warning 'credits: business % could not be settled: %', v_id, sqlerrm;
        end;
    end loop;
    return v_failed;
end $$;

-- ---- Promotions -----------------------------------------------------------------------------------------

-- When a promotion bought now would run. The weekly email goes out from Friday morning to Sunday evening, wherever the
-- fan is: a mention covers one such weekend, the first that hasn't started and has room.
create or replace function fans.credit_promotion_slot(p_service text, p_store_id bigint, p_event_id bigint, p_now timestamptz)
returns table (starts_at timestamptz, ends_at timestamptz)
language plpgsql stable security definer set search_path = '' as $$
declare v fans.credit_service; v_start timestamptz; v_end timestamptz; v_category integer;
begin
    select * into v from fans.credit_service s where s.code = p_service;
    if p_service = 'newsletter' then
        -- Thursday noon UTC to Monday noon UTC.
        v_start := (date_trunc('week', p_now at time zone 'utc') + interval '3 days 12 hours') at time zone 'utc';
        while v_start <= p_now
              or (select count(*) from fans.credit_promotion p where p.service = 'newsletter' and p.starts_at = v_start) >= v.slots
              or exists (select from fans.credit_promotion p where p.service = 'newsletter' and p.starts_at = v_start and p.store_id = p_store_id)
        loop v_start := v_start + interval '7 days'; end loop;
        return query select v_start, v_start + interval '4 days';
        return;
    end if;
    -- Again for the same business or event: it starts when the first one ends.
    select max(p.ends_at) into v_start from fans.credit_promotion p
    where p.service = p_service and p.ends_at > p_now and (p.store_id = p_store_id or p.event_id = p_event_id);
    v_start := coalesce(v_start, p_now);
    v_end := v_start + make_interval(days => v.days);
    if p_service = 'featured' then select s.category_id into v_category from fans.store s where s.store_id = p_store_id; end if;
    if (select count(distinct coalesce(p.store_id, p.event_id)) from fans.credit_promotion p left join fans.store s on s.store_id = p.store_id
        where p.service = p_service and p.starts_at < v_end and p.ends_at > v_start
          and coalesce(p.store_id, p.event_id) <> coalesce(p_store_id, p_event_id)
          and (p_service <> 'featured' or s.category_id is not distinct from v_category)) >= v.slots then return; end if;
    return query select v_start, v_end;
end $$;

-- Buys a promotion for the fan's own business or event. 'ok', or why not: 'off', 'not_found' (not theirs), 'not_ready'
-- (the business isn't listed; the event isn't on the site, or is over), 'unavailable' (the weekly email is switched off),
-- 'full' (every place is taken) or 'no_credits'.
create or replace function fans.fn_public_credit_promote(p_member_id uuid, p_service text, p_target_id bigint, p_now timestamptz)
returns table (outcome text, starts_at timestamptz, ends_at timestamptz)
language plpgsql security definer set search_path = '' as $$
declare v_service fans.credit_service; v_name text; v_ready boolean; v_start timestamptz; v_end timestamptz;
    v_store bigint; v_event bigint;
begin
    if not fans.credit_enabled() then return query select 'off', null::timestamptz, null::timestamptz; return; end if;
    select * into v_service from fans.credit_service s where s.code = p_service and s.code in ('featured', 'event', 'newsletter', 'home');
    if not found then return query select 'not_found', null::timestamptz, null::timestamptz; return; end if;
    if p_service = 'event' then
        v_event := p_target_id;
        select m.title, m.state = 'live' and greatest(m.date_start, m.date_end) >= (p_now at time zone 'utc')::date
        into v_name, v_ready from fans.fn_public_member_event_list(p_member_id) m where m.event_id = p_target_id;
    else
        v_store := p_target_id;
        select s.name, s.status = 'active' into v_name, v_ready from fans.store s where s.store_id = p_target_id and s.member_id = p_member_id;
    end if;
    if not found then return query select 'not_found', null::timestamptz, null::timestamptz; return; end if;
    if not coalesce(v_ready, false) then return query select 'not_ready', null::timestamptz, null::timestamptz; return; end if;
    if p_service = 'newsletter' and not exists (select from fans.email_setting e where e.enabled) then
        return query select 'unavailable', null::timestamptz, null::timestamptz; return;
    end if;
    -- One at a time, so that two buyers can't take the same last place.
    perform pg_advisory_xact_lock(hashtext('fans.credit_promote.' || p_service));
    select x.starts_at, x.ends_at into v_start, v_end from fans.credit_promotion_slot(p_service, v_store, v_event, p_now) x;
    if v_start is null then return query select 'full', null::timestamptz, null::timestamptz; return; end if;
    if not fans.credit_move(p_member_id, -v_service.credits, 'promotion', p_service, v_name, null, null, p_now) then
        return query select 'no_credits', null::timestamptz, null::timestamptz; return;
    end if;
    insert into fans.credit_promotion (member_id, service, store_id, event_id, credits, starts_at, ends_at, created_at)
    values (p_member_id, p_service, v_store, v_event, v_service.credits, v_start, v_end, p_now);
    return query select 'ok', v_start, v_end;
end $$;

-- The businesses or events a promotion shows now; none while credits are off.
create or replace function fans.fn_public_credit_promoted(p_service text, p_now timestamptz)
returns table (target_id bigint, ends_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select coalesce(p.store_id, p.event_id), max(p.ends_at) from fans.credit_promotion p
    left join fans.store s on s.store_id = p.store_id
    where fans.credit_enabled() and p.service = p_service and p.starts_at <= p_now and p.ends_at > p_now
      and (p.store_id is null or s.status = 'active')
    group by 1 order by min(p.promotion_id)
$$;

-- A fan's promotions that are running or still to come.
create or replace function fans.fn_public_credit_promotion_list(p_member_id uuid, p_now timestamptz)
returns table (service text, target_id bigint, starts_at timestamptz, ends_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select p.service, coalesce(p.store_id, p.event_id), p.starts_at, p.ends_at
    from fans.credit_promotion p where p.member_id = p_member_id and p.ends_at > p_now order by p.starts_at, p.promotion_id
$$;

-- ---- Buying a pack -----------------------------------------------------------------------------------------

create or replace function fans.fn_public_credit_order_add(p_member_id uuid, p_pack_id integer, p_now timestamptz)
returns table (order_id uuid, usd_cents integer, credits integer)
language plpgsql security definer set search_path = '' as $$
begin
    if fans.fn_public_credit_balance(p_member_id, p_now) is null then return; end if;
    return query insert into fans.credit_order as o (member_id, usd_cents, credits, created_at)
        select p_member_id, k.usd_cents, k.credits, p_now from fans.credit_pack k where k.pack_id = p_pack_id
        returning o.order_id, o.usd_cents, o.credits;
end $$;

-- A payment came in. Gives the credits once, however often the payment company says so, then pays for listings that
-- were waiting. 'ok', 'already', 'not_found', 'mismatch' (another amount or currency) or 'no_member' (account deleted since).
create or replace function fans.fn_public_credit_order_paid(p_order_id uuid, p_usd_cents integer, p_currency text,
    p_payment_ref text, p_now timestamptz) returns text
language plpgsql security definer set search_path = '' as $$
declare v fans.credit_order;
begin
    select * into v from fans.credit_order o where o.order_id = p_order_id for update;
    if not found then return 'not_found'; end if;
    if v.status = 'paid' then return 'already'; end if;
    if lower(p_currency) is distinct from 'usd' or p_usd_cents is distinct from v.usd_cents then return 'mismatch'; end if;
    update fans.credit_order o set status = 'paid', paid_at = p_now, payment_ref = left(p_payment_ref, 200) where o.order_id = p_order_id;
    if v.member_id is null or not fans.credit_move(v.member_id, v.credits, 'purchase', null, null, p_order_id, null, p_now) then
        return 'no_member';
    end if;
    perform fans.fn_public_credit_settle_all(v.member_id, p_now);
    return 'ok';
end $$;

-- ---- Reminders ------------------------------------------------------------------------------------------------

-- Takes the next owner whose credits don't cover the listings that renew in the next 7 days, once per month of a listing.
create or replace function fans.fn_public_credit_reminder_claim(p_now timestamptz)
returns table (member_id uuid, email text, lang text, renews_at timestamptz, needed integer, balance integer, store_ids bigint[])
language plpgsql security definer set search_path = '' as $$
declare v record;
begin
    if not fans.credit_enabled() then return; end if;
    select s.member_id as id, m.email::text as address, m.lang::text as speaks, min(p.paid_until) as at,
           sum(fans.credit_price(cardinality(s.ways) - 1, fans.credit_wants_media(s)))::integer as needs,
           coalesce(max(a.balance), 0) as has, array_agg(s.store_id) as ids
    into v
    from fans.credit_plan p join fans.store s on s.store_id = p.store_id and s.status = 'active'
    join fans.member m on m.member_id = s.member_id and m.status = 'active'
    left join fans.credit_account a on a.member_id = s.member_id
    where p.paid_until > p_now and p.paid_until <= p_now + interval '7 days'
    group by s.member_id, m.email, m.lang
    having sum(fans.credit_price(cardinality(s.ways) - 1, fans.credit_wants_media(s))) > coalesce(max(a.balance), 0)
       and bool_or(p.reminded_for is distinct from p.paid_until)
    order by min(p.paid_until), s.member_id limit 1;
    if v.id is null then return; end if;
    perform from fans.credit_account a where a.member_id = v.id for update;
    update fans.credit_plan p set reminded_for = p.paid_until where p.store_id = any (v.ids) and p.reminded_for is distinct from p.paid_until;
    if not found then return; end if;
    return query select v.id, v.address, v.speaks, v.at, v.needs, v.has, v.ids;
end $$;

create or replace function fans.fn_public_credit_reminder_release(p_store_ids bigint[]) returns void
language sql security definer set search_path = '' as $$
    update fans.credit_plan set reminded_for = null where store_id = any (p_store_ids)
$$;

-- For the fan's data download.
create or replace function fans.fn_public_credit_export(p_member_id uuid) returns text
language sql stable security definer set search_path = '' as $$
    select jsonb_build_object(
        'balance', coalesce((select a.balance from fans.credit_account a where a.member_id = p_member_id), 0),
        'history', (select coalesce(jsonb_agg(jsonb_build_object('credits', e.delta, 'balance', e.balance, 'kind', e.kind,
            'service', e.service, 'for', e.subject, 'at', e.created_at) order by e.entry_id), '[]') from fans.credit_entry e where e.member_id = p_member_id),
        'orders', (select coalesce(jsonb_agg(jsonb_build_object('usd_cents', o.usd_cents, 'credits', o.credits, 'status', o.status,
            'at', o.created_at, 'paid_at', o.paid_at) order by o.created_at), '[]') from fans.credit_order o where o.member_id = p_member_id))::text
$$;

-- ---- The admin page (owners only) ---------------------------------------------------------------------------------

create or replace function fans.fn_public_credit_admin_summary(p_now timestamptz)
returns table (enabled boolean, welcome integer, held bigint, sold_cents bigint, sold_cents_30 bigint, spent_30 bigint)
language sql stable security definer set search_path = '' as $$
    select s.enabled, s.welcome, (select coalesce(sum(a.balance), 0) from fans.credit_account a),
           (select coalesce(sum(o.usd_cents), 0) from fans.credit_order o where o.status = 'paid'),
           (select coalesce(sum(o.usd_cents), 0) from fans.credit_order o where o.status = 'paid' and o.paid_at > p_now - interval '30 days'),
           (select coalesce(-sum(e.delta), 0) from fans.credit_entry e where e.kind in ('listing', 'promotion') and e.created_at > p_now - interval '30 days')
    from fans.credit_setting s
$$;

create or replace function fans.fn_public_credit_admin_entry_list(p_limit integer)
returns table (email text, delta integer, balance integer, kind text, service text, subject text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select m.email::text, e.delta, e.balance, e.kind, e.service, e.subject, e.created_at
    from fans.credit_entry e join fans.member m on m.member_id = e.member_id
    order by e.entry_id desc limit least(greatest(p_limit, 0), 500)
$$;

-- Switching on gives listed businesses that show more than the free part 30 free days, so nothing disappears that day.
create or replace function fans.fn_public_credit_admin_switch(p_actor_id uuid, p_enabled boolean, p_now timestamptz) returns boolean
language plpgsql security definer set search_path = '' as $$
declare v_was boolean;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return false; end if;
    select s.enabled into v_was from fans.credit_setting s for update;
    update fans.credit_setting set enabled = p_enabled, updated_at = p_now, updated_by = p_actor_id;
    if p_enabled and not v_was then
        insert into fans.credit_plan (store_id, extras, media, paid_until)
        select s.store_id, cardinality(s.ways) - 1, w.media, p_now + interval '30 days'
        from fans.store s cross join lateral (select fans.credit_wants_media(s) as media) w
        where s.status = 'active' and (cardinality(s.ways) > 1 or w.media)
        on conflict (store_id) do update set extras = greatest(excluded.extras, credit_plan.extras),
            media = excluded.media or credit_plan.media, paid_until = greatest(excluded.paid_until, credit_plan.paid_until);
    end if;
    return true;
end $$;

create or replace function fans.fn_public_credit_admin_price(p_actor_id uuid, p_code text, p_credits integer) returns text
language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    if p_credits is null or p_credits not between 1 and 100000 then return 'invalid'; end if;
    update fans.credit_service set credits = p_credits where code = p_code;
    return case when found then 'ok' else 'invalid' end;
end $$;

create or replace function fans.fn_public_credit_admin_pack(p_actor_id uuid, p_pack_id integer, p_usd_cents integer, p_credits integer) returns text
language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    if p_usd_cents is null or p_credits is null or p_usd_cents not between 100 and 1000000 or p_credits not between 1 and 1000000 then return 'invalid'; end if;
    update fans.credit_pack set usd_cents = p_usd_cents, credits = p_credits where pack_id = p_pack_id;
    return case when found then 'ok' else 'invalid' end;
end $$;

-- Gives credits to a fan or takes some back (after a refund, for example). 'ok', 'not_allowed', 'invalid', 'not_found' or 'too_low'.
create or replace function fans.fn_public_credit_admin_adjust(p_actor_id uuid, p_email text, p_delta integer, p_note text, p_now timestamptz) returns text
language plpgsql security definer set search_path = '' as $$
declare v_member uuid;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    if p_delta is null or p_delta = 0 or abs(p_delta) > 100000 or coalesce(btrim(p_note), '') = '' then return 'invalid'; end if;
    select m.member_id into v_member from fans.member m where lower(m.email::text) = lower(btrim(p_email)) and m.status = 'active';
    if not found then return 'not_found'; end if;
    if not fans.credit_move(v_member, p_delta, 'admin', null, btrim(p_note), null, p_actor_id, p_now) then return 'too_low'; end if;
    return 'ok';
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig, p.proname as name
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'credit\_%' or p.proname like 'fn\_public\_credit\_%'
            or p.proname in ('fn_public_market_status_set', 'fn_public_market_business_search_way', 'fn_public_market_business_map_way'))
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if f.name like 'fn\_public\_%' and exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
end $$;

commit;
