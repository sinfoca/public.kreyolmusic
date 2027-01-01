-- Trust in business listings: the "Verified" badge (given by an admin after checks), members' reviews with the owner's
-- reply, private reports about a business, and the notice the team can put on a listing.
-- Requires 004_market.sql, 010_member_profile.sql, 012_admin.sql, 021_ways_to_buy.sql and 030_credits.sql. New tables,
-- functions and one trigger in the "fans" schema; replaces fn_public_fan_member_export with the same signature (a fan's
-- download now has their reviews, reports and badge requests), so the site's previous version keeps working: run it
-- BEFORE deploying the version that uses it.
-- Safe to run twice (run it again if 010 is ever run again). Rollback: database/fans/038_business_trust.down.sql

begin;

-- ---- The badge --------------------------------------------------------------------------------------
-- A business has the badge while it isn't paused and hasn't expired. checks: what the team confirmed, shown to visitors.
create table if not exists fans.store_badge (
    store_id      bigint primary key references fans.store (store_id) on delete cascade,
    checks        text[] not null check (checks <@ array['phone', 'address', 'city', 'registration', 'id', 'video']::text[]),
    verified_at   timestamptz not null,
    expires_at    timestamptz not null,
    verified_by   uuid not null,
    paused_at     timestamptz,
    paused_fields text[] not null default '{}',
    check (expires_at > verified_at)
);

-- What an owner sends to get the badge, and where the team is with it. waiting: for the team; asked: for the owner.
create table if not exists fans.store_badge_request (
    request_id     bigint generated always as identity primary key,
    store_id       bigint not null references fans.store (store_id) on delete cascade,
    status         text not null default 'waiting' check (status in ('waiting', 'asked', 'given', 'refused')),
    phone          text not null check (length(phone) between 6 and 20),
    best_time      text check (length(best_time) <= 120),
    place_kind     text not null check (place_kind in ('address', 'city')),
    business_kind  text not null check (business_kind in ('registration', 'id', 'video')),
    done           text[] not null default '{}' check (done <@ array['phone', 'place', 'business']::text[]),
    admin_note     text check (length(admin_note) <= 1000),
    message        text check (length(message) <= 1000),
    created_at     timestamptz not null,
    updated_at     timestamptz not null,
    decided_by     uuid
);
create unique index if not exists store_badge_request_open on fans.store_badge_request (store_id) where status in ('waiting', 'asked');
create index if not exists store_badge_request_store on fans.store_badge_request (store_id, request_id desc);

-- ---- Reviews ---------------------------------------------------------------------------------------
-- One per member and business. waiting: not read by the team yet; shown: on the page; refused, removed: broke the rules.
create table if not exists fans.store_review (
    review_id        bigint generated always as identity primary key,
    store_id         bigint not null references fans.store (store_id) on delete cascade,
    member_id        uuid not null references fans.member (member_id) on delete cascade,
    stars            smallint not null check (stars between 1 and 5),
    bought           text not null check (length(bought) between 2 and 80),
    bought_on        date not null,
    body             text not null check (length(body) between 2 and 1500),
    status           text not null default 'waiting' check (status in ('waiting', 'shown', 'refused', 'removed')),
    receipt_checked  boolean not null default false,
    decision_reason  text check (decision_reason in ('customer', 'other_business', 'private', 'competitor')),
    decided_at       timestamptz,
    decided_by       uuid,
    reply            text check (length(reply) between 2 and 1000),
    replied_at       timestamptz,
    dispute          text check (dispute in ('customer', 'other_business', 'private', 'competitor')),
    dispute_text     text check (length(dispute_text) <= 1000),
    dispute_state    text check (dispute_state in ('open', 'asked', 'kept')),
    disputed_at      timestamptz,
    created_at       timestamptz not null,
    updated_at       timestamptz not null,
    unique (store_id, member_id)
);
create index if not exists store_review_shown on fans.store_review (store_id, created_at desc) where status = 'shown';
create index if not exists store_review_member on fans.store_review (member_id);

-- ---- Reports and notices ---------------------------------------------------------------------------
create table if not exists fans.store_report (
    report_id   bigint generated always as identity primary key,
    store_id    bigint not null references fans.store (store_id) on delete cascade,
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    review_id   bigint references fans.store_review (review_id) on delete set null,
    reason      text not null check (reason in ('paid', 'promised', 'fake', 'contact', 'review', 'other')),
    details     text not null check (length(details) between 2 and 2000),
    status      text not null default 'open' check (status in ('open', 'closed')),
    created_at  timestamptz not null,
    closed_at   timestamptz,
    closed_by   uuid
);
create index if not exists store_report_store on fans.store_report (store_id, status);
create index if not exists store_report_member on fans.store_report (member_id);

-- The orange warning on a listing. No text of its own: visitors read the standard one in their language.
create table if not exists fans.store_notice (
    store_id   bigint primary key references fans.store (store_id) on delete cascade,
    body       text check (length(body) between 2 and 600),
    posted_at  timestamptz not null,
    posted_by  uuid not null
);

-- What the team did about a business, for the team only.
create table if not exists fans.store_trust_event (
    event_id    bigint generated always as identity primary key,
    store_id    bigint not null references fans.store (store_id) on delete cascade,
    action      text not null,
    note        text,
    actor_id    uuid not null,
    created_at  timestamptz not null
);
create index if not exists store_trust_event_store on fans.store_trust_event (store_id, event_id desc);

-- Papers and photos only the team sees. Badge papers and receipts are deleted once the team has decided.
create table if not exists fans.store_private_file (
    file_id     uuid primary key default gen_random_uuid(),
    request_id  bigint references fans.store_badge_request (request_id) on delete cascade,
    review_id   bigint unique references fans.store_review (review_id) on delete cascade,
    report_id   bigint references fans.store_report (report_id) on delete cascade,
    kind        text not null check (kind in ('place', 'business', 'receipt', 'report')),
    content     bytea not null check (octet_length(content) between 1 and 8388608),
    file_type   text not null check (file_type in ('image/png', 'image/jpeg', 'image/webp', 'application/pdf')),
    created_at  timestamptz not null,
    check (num_nonnulls(request_id, review_id, report_id) = 1)
);
create index if not exists store_private_file_request on fans.store_private_file (request_id) where request_id is not null;
create index if not exists store_private_file_report on fans.store_private_file (report_id) where report_id is not null;

alter table fans.store_badge         enable row level security;
alter table fans.store_badge_request enable row level security;
alter table fans.store_review        enable row level security;
alter table fans.store_report        enable row level security;
alter table fans.store_notice        enable row level security;
alter table fans.store_trust_event   enable row level security;
alter table fans.store_private_file  enable row level security;

-- ---- Helpers ---------------------------------------------------------------------------------------
create or replace function fans.trust_verified(p_store_id bigint, p_now timestamptz)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (select from fans.store_badge b where b.store_id = p_store_id and b.paused_at is null and b.expires_at > p_now);
$$;

-- The reviews visitors see: read by the team, from members in good standing.
create or replace function fans.trust_reviews(p_store_id bigint)
returns setof fans.store_review language sql stable security definer set search_path = '' as $$
    select r.* from fans.store_review r join fans.member m on m.member_id = r.member_id
    where r.store_id = p_store_id and r.status = 'shown' and m.status = 'active';
$$;

create or replace function fans.trust_listed(p_store_id bigint, p_now timestamptz)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (select from fans.store s where s.store_id = p_store_id
                   and fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now));
$$;

create or replace function fans.trust_note(p_store_id bigint, p_actor_id uuid, p_action text, p_note text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    insert into fans.store_trust_event (store_id, action, note, actor_id, created_at)
    values (p_store_id, p_action, nullif(btrim(p_note), ''), p_actor_id, p_now);
$$;

-- A new name, phone number or address hides the badge until the team checks it, however the business was saved.
create or replace function fans.trust_badge_pause()
returns trigger language plpgsql security definer set search_path = '' as $$
declare v text[];
begin
    v := array_remove(array[
        case when new.name is distinct from old.name then 'name' end,
        case when new.phone is distinct from old.phone or new.whatsapp is distinct from old.whatsapp then 'phone' end,
        case when (new.address, new.city, new.country_code) is distinct from (old.address, old.city, old.country_code)
             then 'address' end], null);
    if cardinality(v) > 0 then
        update fans.store_badge b set paused_at = coalesce(b.paused_at, new.updated_at),
            paused_fields = array(select distinct f from unnest(b.paused_fields || v) f order by f)
        where b.store_id = new.store_id;
    end if;
    return null;
end $$;
drop trigger if exists store_badge_pause on fans.store;
create trigger store_badge_pause after update of name, phone, whatsapp, address, city, country_code on fans.store
    for each row execute function fans.trust_badge_pause();

-- ---- What visitors see -----------------------------------------------------------------------------
create or replace function fans.fn_public_trust_card_list(p_store_ids bigint[], p_now timestamptz)
returns table (store_id bigint, verified boolean, review_count integer, average numeric, has_notice boolean)
language sql stable security definer set search_path = '' as $$
    select s.store_id, fans.trust_verified(s.store_id, p_now), r.n, r.a,
           exists (select from fans.store_notice n where n.store_id = s.store_id)
    from fans.store s
    cross join lateral (select count(*)::integer as n, avg(x.stars) as a from fans.trust_reviews(s.store_id) x) r
    where s.store_id = any (p_store_ids);
$$;

create or replace function fans.fn_public_trust_detail(p_store_id bigint, p_now timestamptz)
returns table (verified boolean, checks text[], verified_at timestamptz, expires_at timestamptz, paused_at timestamptz,
    review_count integer, average numeric, star_counts integer[], has_notice boolean, notice text, notice_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select fans.trust_verified(s.store_id, p_now), coalesce(b.checks, '{}'), b.verified_at, b.expires_at, b.paused_at,
           r.n, r.a, r.c, n.store_id is not null, n.body, n.posted_at
    from fans.store s
    left join fans.store_badge b on b.store_id = s.store_id
    left join fans.store_notice n on n.store_id = s.store_id
    cross join lateral (select count(*)::integer as n, avg(x.stars) as a,
        array[count(*) filter (where x.stars = 1), count(*) filter (where x.stars = 2), count(*) filter (where x.stars = 3),
              count(*) filter (where x.stars = 4), count(*) filter (where x.stars = 5)]::integer[] as c
        from fans.trust_reviews(s.store_id) x) r
    where s.store_id = p_store_id;
$$;

create or replace function fans.fn_public_trust_review_list(p_store_id bigint, p_limit integer, p_offset integer)
returns table (review_id bigint, reviewer text, stars smallint, bought text, bought_on date, body text,
    receipt_checked boolean, created_at timestamptz, reply text, replied_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select r.review_id, m.display_name, r.stars, r.bought, r.bought_on, r.body, r.receipt_checked, r.created_at, r.reply, r.replied_at
    from fans.trust_reviews(p_store_id) r join fans.member m on m.member_id = r.member_id
    order by r.created_at desc, r.review_id desc
    limit greatest(least(p_limit, 200), 0) offset greatest(p_offset, 0);
$$;

-- As fn_public_market_business_search_way (030), with "verified businesses only" and "best rated first" (a business needs
-- three reviews to be ranked; the others follow, newest first).
create or replace function fans.fn_public_trust_search(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_city text, p_way text, p_pattern text, p_verified boolean, p_rated boolean,
    p_now timestamptz, p_limit integer, p_offset integer)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz,
    category_id integer, subcategory_id integer, country_code text, city text, total_count bigint,
    ways text[], main_way text, visit_mode text, worldwide boolean, serves text[], main_link text, hours text)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at,
           s.category_id, s.subcategory_id, s.country_code, s.city, count(*) over (),
           w.ways, s.main_way, s.visit_mode, s.worldwide, s.serves, fans.fn_public_market_main_link(s), s.hours
    from fans.store s
    cross join lateral (select fans.credit_shown_ways(s, p_now) as ways) w
    left join lateral (select count(*) as n, avg(x.stars) as a from fans.trust_reviews(s.store_id) x) r on p_rated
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
      and (not p_verified or fans.trust_verified(s.store_id, p_now))
    order by case when p_rated and r.n >= 3 then r.a end desc nulls last, case when p_rated and r.n >= 3 then r.n end desc nulls last,
             case when not p_rated and p_category_id is not null and fans.credit_enabled()
                  and exists (select from fans.credit_promotion p where p.service = 'featured' and p.store_id = s.store_id
                              and p.starts_at <= p_now and p.ends_at > p_now)
                  then md5(s.store_id || to_char(p_now, 'YYYYMMDDHH24')) end nulls last,
             s.approved_at desc, s.store_id desc
    limit greatest(least(p_limit, 200), 0) offset greatest(p_offset, 0);
$$;

-- ---- What members do -------------------------------------------------------------------------------
create or replace function fans.fn_public_trust_review_mine(p_store_id bigint, p_member_id uuid)
returns table (review_id bigint, stars smallint, bought text, bought_on date, body text, status text,
    decision_reason text, dispute_state text)
language sql stable security definer set search_path = '' as $$
    select r.review_id, r.stars, r.bought, r.bought_on, r.body, r.status, r.decision_reason, r.dispute_state
    from fans.store_review r where r.store_id = p_store_id and r.member_id = p_member_id;
$$;

-- 'waiting' (the team reads it first), 'shown' (only a receipt was added to a review on the page), 'own', 'not_found'
-- or 'not_allowed'.
create or replace function fans.fn_public_trust_review_save(p_store_id bigint, p_member_id uuid, p_stars integer,
    p_bought text, p_bought_on date, p_body text, p_receipt bytea, p_receipt_type text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v fans.store_review; v_same boolean; v_id bigint; v_status text;
begin
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then return 'not_allowed'; end if;
    if exists (select from fans.store s where s.store_id = p_store_id and s.member_id = p_member_id) then return 'own'; end if;
    if not fans.trust_listed(p_store_id, p_now) then return 'not_found'; end if;
    select * into v from fans.store_review r where r.store_id = p_store_id and r.member_id = p_member_id for update;
    v_same := v.review_id is not null and v.status = 'shown'
        and (v.stars, v.bought, v.bought_on, v.body) is not distinct from (p_stars::smallint, p_bought, p_bought_on, p_body);
    insert into fans.store_review as r (store_id, member_id, stars, bought, bought_on, body, created_at, updated_at)
    values (p_store_id, p_member_id, p_stars, p_bought, p_bought_on, p_body, p_now, p_now)
    on conflict (store_id, member_id) do update set stars = excluded.stars, bought = excluded.bought,
        bought_on = excluded.bought_on, body = excluded.body, updated_at = excluded.updated_at,
        status = case when v_same then r.status else 'waiting' end,
        receipt_checked = r.receipt_checked and v_same,
        reply = case when v_same then r.reply end, replied_at = case when v_same then r.replied_at end,
        dispute_state = case when r.dispute_state in ('open', 'asked') then 'open' when v_same then r.dispute_state end
    returning r.review_id, r.status into v_id, v_status;
    if p_receipt is not null then
        insert into fans.store_private_file as f (review_id, kind, content, file_type, created_at)
        values (v_id, 'receipt', p_receipt, p_receipt_type, p_now)
        on conflict (review_id) do update set content = excluded.content, file_type = excluded.file_type, created_at = excluded.created_at;
    end if;
    return v_status;
end $$;

create or replace function fans.fn_public_trust_review_delete(p_store_id bigint, p_member_id uuid)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    delete from fans.store_review r where r.store_id = p_store_id and r.member_id = p_member_id;
    return found;
end $$;

-- The report's id, or null: not an active member, no such business, or five of their reports about it are still open.
create or replace function fans.fn_public_trust_report_add(p_store_id bigint, p_member_id uuid, p_review_id bigint,
    p_reason text, p_details text, p_now timestamptz)
returns bigint language plpgsql security definer set search_path = '' as $$
declare v_id bigint;
begin
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active')
       or not fans.trust_listed(p_store_id, p_now)
       or (select count(*) from fans.store_report r where r.store_id = p_store_id and r.member_id = p_member_id and r.status = 'open') >= 5
    then return null; end if;
    insert into fans.store_report (store_id, member_id, review_id, reason, details, created_at)
    values (p_store_id, p_member_id,
            (select r.review_id from fans.store_review r where r.review_id = p_review_id and r.store_id = p_store_id),
            p_reason, p_details, p_now)
    returning report_id into v_id;
    return v_id;
end $$;

create or replace function fans.fn_public_trust_report_file_add(p_report_id bigint, p_member_id uuid, p_content bytea,
    p_file_type text, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    insert into fans.store_private_file (report_id, kind, content, file_type, created_at)
    select r.report_id, 'report', p_content, p_file_type, p_now from fans.store_report r
    where r.report_id = p_report_id and r.member_id = p_member_id and r.status = 'open'
      and (select count(*) from fans.store_private_file f where f.report_id = r.report_id) < 3;
    return found;
end $$;

-- ---- What owners do --------------------------------------------------------------------------------
-- Each of a member's businesses with its badge, its latest request and its reviews, for "My businesses".
create or replace function fans.fn_public_trust_mine_list(p_member_id uuid, p_now timestamptz)
returns table (store_id bigint, verified boolean, expires_at timestamptz, paused_at timestamptz, paused_fields text[],
    request_status text, request_message text, request_phone text, request_best_time text, request_place text,
    request_business text, request_files text[], review_count integer, average numeric, unanswered integer, has_notice boolean)
language sql stable security definer set search_path = '' as $$
    select s.store_id, fans.trust_verified(s.store_id, p_now), b.expires_at, b.paused_at, coalesce(b.paused_fields, '{}'),
           q.status, q.message, q.phone, q.best_time, q.place_kind, q.business_kind,
           array(select f.kind from fans.store_private_file f where f.request_id = q.request_id order by f.kind),
           r.n, r.a, r.u, exists (select from fans.store_notice n where n.store_id = s.store_id)
    from fans.store s
    left join fans.store_badge b on b.store_id = s.store_id
    left join lateral (select * from fans.store_badge_request x where x.store_id = s.store_id order by x.request_id desc limit 1) q on true
    cross join lateral (select count(*)::integer as n, avg(x.stars) as a, (count(*) filter (where x.reply is null))::integer as u
                        from fans.trust_reviews(s.store_id) x) r
    where s.member_id = p_member_id;
$$;

-- 'ok', 'not_found', 'already' (the badge is good for more than 60 days) or 'missing' (a paper it needs wasn't sent).
-- Answering the team's question updates the same request; a new paper replaces the old one.
create or replace function fans.fn_public_trust_badge_ask(p_store_id bigint, p_member_id uuid, p_phone text,
    p_best_time text, p_place_kind text, p_business_kind text, p_place bytea, p_place_type text, p_business bytea,
    p_business_type text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v_id bigint; v_old fans.store_badge_request;
begin
    if not exists (select from fans.store s where s.store_id = p_store_id and s.member_id = p_member_id and s.status <> 'suspended')
        then return 'not_found'; end if;
    if exists (select from fans.store_badge b where b.store_id = p_store_id and b.paused_at is null
               and b.expires_at > p_now + interval '60 days') then return 'already'; end if;
    select * into v_old from fans.store_badge_request q where q.store_id = p_store_id and q.status in ('waiting', 'asked') for update;
    if (p_place_kind = 'address' and p_place is null and not exists (select from fans.store_private_file f
            where f.request_id = v_old.request_id and f.kind = 'place'))
       or (p_business_kind <> 'video' and p_business is null and not (v_old.business_kind is not distinct from p_business_kind
            and exists (select from fans.store_private_file f where f.request_id = v_old.request_id and f.kind = 'business')))
    then return 'missing'; end if;
    if v_old.request_id is null then
        insert into fans.store_badge_request (store_id, phone, best_time, place_kind, business_kind, created_at, updated_at)
        values (p_store_id, p_phone, p_best_time, p_place_kind, p_business_kind, p_now, p_now) returning request_id into v_id;
    else
        v_id := v_old.request_id;
        update fans.store_badge_request q set status = 'waiting', phone = p_phone, best_time = p_best_time, place_kind = p_place_kind,
            business_kind = p_business_kind, updated_at = p_now,
            done = array(select d from unnest(q.done) d where (d <> 'phone' or q.phone = p_phone)
                and (d <> 'place' or (q.place_kind = p_place_kind and p_place is null))
                and (d <> 'business' or (q.business_kind = p_business_kind and p_business is null)))
        where q.request_id = v_id;
    end if;
    delete from fans.store_private_file f where f.request_id = v_id
        and ((f.kind = 'place' and (p_place is not null or p_place_kind = 'city'))
             or (f.kind = 'business' and (p_business is not null or p_business_kind = 'video')));
    if p_place is not null and p_place_kind = 'address' then
        insert into fans.store_private_file (request_id, kind, content, file_type, created_at) values (v_id, 'place', p_place, p_place_type, p_now);
    end if;
    if p_business is not null and p_business_kind <> 'video' then
        insert into fans.store_private_file (request_id, kind, content, file_type, created_at) values (v_id, 'business', p_business, p_business_type, p_now);
    end if;
    return 'ok';
end $$;

create or replace function fans.fn_public_trust_owner_review_list(p_store_id bigint, p_member_id uuid, p_limit integer)
returns table (review_id bigint, reviewer text, stars smallint, bought text, bought_on date, body text,
    receipt_checked boolean, created_at timestamptz, reply text, replied_at timestamptz, dispute_state text)
language sql stable security definer set search_path = '' as $$
    select r.review_id, m.display_name, r.stars, r.bought, r.bought_on, r.body, r.receipt_checked, r.created_at, r.reply, r.replied_at, r.dispute_state
    from fans.store s cross join lateral fans.trust_reviews(s.store_id) r join fans.member m on m.member_id = r.member_id
    where s.store_id = p_store_id and s.member_id = p_member_id
    order by (r.reply is null and r.dispute_state is null) desc, r.created_at desc, r.review_id desc limit p_limit;
$$;

-- An empty reply takes the old one away.
create or replace function fans.fn_public_trust_review_reply(p_review_id bigint, p_member_id uuid, p_reply text, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    update fans.store_review r set reply = p_reply, replied_at = case when p_reply is not null then p_now end
    from fans.store s where s.store_id = r.store_id and s.member_id = p_member_id and s.status <> 'suspended'
      and r.review_id = p_review_id and r.status = 'shown';
    return found;
end $$;

-- Once per review: after the team decided to keep it, the owner can't ask again.
create or replace function fans.fn_public_trust_review_dispute(p_review_id bigint, p_member_id uuid, p_reason text,
    p_text text, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    update fans.store_review r set dispute = p_reason, dispute_text = p_text, dispute_state = 'open', disputed_at = p_now
    from fans.store s where s.store_id = r.store_id and s.member_id = p_member_id
      and r.review_id = p_review_id and r.status = 'shown' and r.dispute_state is null;
    return found;
end $$;

-- ---- What the team does (admins with the Business section) -------------------------------------------
create or replace function fans.fn_public_trust_admin_counts(p_actor_id uuid, p_now timestamptz)
returns table (requests integer, paused integer, reports integer, reviews integer, disputes integer)
language sql stable security definer set search_path = '' as $$
    select (select count(*)::integer from fans.store_badge_request where status = 'waiting'),
           (select count(*)::integer from fans.store_badge where paused_at is not null and expires_at > p_now),
           (select count(*)::integer from fans.store_report where status = 'open'),
           (select count(*)::integer from fans.store_review where status = 'waiting'),
           (select count(*)::integer from fans.store_review where status = 'shown' and dispute_state = 'open')
    where fans.fn_public_admin_can(p_actor_id, 'business');
$$;

create or replace function fans.fn_public_trust_admin_request_list(p_actor_id uuid)
returns table (request_id bigint, store_id bigint, name text, status text, phone text, best_time text, place_kind text,
    business_kind text, done text[], admin_note text, message text, created_at timestamptz, updated_at timestamptz,
    store_phone text, address text, city text, country_code text, category_id integer, subcategory_id integer,
    owner_name text, owner_email text, owner_lang text, place_file uuid, business_file uuid)
language sql stable security definer set search_path = '' as $$
    select q.request_id, q.store_id, s.name, q.status, q.phone, q.best_time, q.place_kind, q.business_kind, q.done, q.admin_note, q.message,
           q.created_at, q.updated_at, s.phone, s.address, s.city, s.country_code, s.category_id, s.subcategory_id,
           m.display_name, m.email, m.lang,
           (select f.file_id from fans.store_private_file f where f.request_id = q.request_id and f.kind = 'place' limit 1),
           (select f.file_id from fans.store_private_file f where f.request_id = q.request_id and f.kind = 'business' limit 1)
    from fans.store_badge_request q join fans.store s on s.store_id = q.store_id join fans.member m on m.member_id = s.member_id
    where q.status in ('waiting', 'asked') and fans.fn_public_admin_can(p_actor_id, 'business')
    order by q.status desc, q.updated_at, q.request_id;
$$;

-- p_action: save (keep the ticks and the note), give, ask or refuse (both with a message for the owner).
-- p_updated_at: the request as the admin saw it; 'changed' when the owner sent something new since.
create or replace function fans.fn_public_trust_admin_request_decide(p_actor_id uuid, p_request_id bigint, p_updated_at timestamptz,
    p_action text, p_done text[], p_note text, p_message text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare q fans.store_badge_request;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'business') then return 'not_allowed'; end if;
    select * into q from fans.store_badge_request x where x.request_id = p_request_id and x.status in ('waiting', 'asked') for update;
    if q.request_id is null then return 'not_found'; end if;
    if q.updated_at <> p_updated_at then return 'changed'; end if;
    if p_action not in ('save', 'give', 'ask', 'refuse') or (p_action in ('ask', 'refuse') and coalesce(btrim(p_message), '') = '')
       or (p_action = 'give' and not p_done @> array['phone', 'place', 'business']::text[]) then return 'invalid'; end if;
    update fans.store_badge_request x set done = p_done, admin_note = nullif(btrim(p_note), ''),
        message = case when p_action in ('ask', 'refuse') then btrim(p_message) else x.message end,
        status = case p_action when 'give' then 'given' when 'ask' then 'asked' when 'refuse' then 'refused' else x.status end,
        decided_by = case when p_action = 'save' then x.decided_by else p_actor_id end
    where x.request_id = q.request_id;
    if p_action = 'give' then
        insert into fans.store_badge as b (store_id, checks, verified_at, expires_at, verified_by)
        values (q.store_id, array['phone', q.place_kind, q.business_kind], p_now, p_now + interval '12 months', p_actor_id)
        on conflict (store_id) do update set checks = excluded.checks, verified_at = excluded.verified_at,
            expires_at = excluded.expires_at, verified_by = excluded.verified_by, paused_at = null, paused_fields = '{}';
    end if;
    if p_action in ('give', 'refuse') then
        delete from fans.store_private_file f where f.request_id = q.request_id;
    end if;
    if p_action <> 'save' then
        perform fans.trust_note(q.store_id, p_actor_id, 'badge.' || p_action, case when p_action <> 'give' then p_message end, p_now);
    end if;
    return 'ok';
end $$;

create or replace function fans.fn_public_trust_admin_badge_list(p_actor_id uuid, p_now timestamptz)
returns table (store_id bigint, name text, phone text, whatsapp text, address text, city text, country_code text,
    checks text[], verified_at timestamptz, expires_at timestamptz, paused_at timestamptz, paused_fields text[],
    owner_name text, owner_email text, owner_lang text)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.name, s.phone, s.whatsapp, s.address, s.city, s.country_code, b.checks, b.verified_at, b.expires_at, b.paused_at,
           b.paused_fields, m.display_name, m.email, m.lang
    from fans.store_badge b join fans.store s on s.store_id = b.store_id join fans.member m on m.member_id = s.member_id
    where b.expires_at > p_now and fans.fn_public_admin_can(p_actor_id, 'business')
    order by b.paused_at nulls last, b.expires_at, s.store_id;
$$;

-- Shows a paused badge again (p_keep), or takes a badge away.
create or replace function fans.fn_public_trust_admin_badge_set(p_actor_id uuid, p_store_id bigint, p_keep boolean, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_can(p_actor_id, 'business') then return 'not_allowed'; end if;
    if p_keep then update fans.store_badge b set paused_at = null, paused_fields = '{}' where b.store_id = p_store_id and b.paused_at is not null;
    else delete from fans.store_badge b where b.store_id = p_store_id; end if;
    if not found then return 'not_found'; end if;
    perform fans.trust_note(p_store_id, p_actor_id, case when p_keep then 'badge.resume' else 'badge.remove' end, null, p_now);
    return 'ok';
end $$;

-- Businesses with open reports or a notice, those with the most reports first.
create or replace function fans.fn_public_trust_admin_case_list(p_actor_id uuid, p_now timestamptz)
returns table (store_id bigint, name text, status text, created_at timestamptz, category_id integer, city text, country_code text,
    verified boolean, notice text, notice_at timestamptz, open_reports integer, owner_name text, owner_email text, owner_lang text)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.name, s.status, s.created_at, s.category_id, s.city, s.country_code, fans.trust_verified(s.store_id, p_now),
           n.body, n.posted_at, r.n, m.display_name, m.email, m.lang
    from fans.store s join fans.member m on m.member_id = s.member_id
    left join fans.store_notice n on n.store_id = s.store_id
    cross join lateral (select count(*)::integer as n from fans.store_report x where x.store_id = s.store_id and x.status = 'open') r
    where (r.n > 0 or n.store_id is not null) and fans.fn_public_admin_can(p_actor_id, 'business')
    order by r.n desc, s.store_id;
$$;

create or replace function fans.fn_public_trust_admin_report_list(p_actor_id uuid)
returns table (report_id bigint, store_id bigint, reason text, details text, created_at timestamptz, reporter text,
    reporter_email text, files uuid[], review_id bigint, review_body text, review_stars smallint, reviewer text)
language sql stable security definer set search_path = '' as $$
    select r.report_id, r.store_id, r.reason, r.details, r.created_at, m.display_name, m.email,
           array(select f.file_id from fans.store_private_file f where f.report_id = r.report_id order by f.created_at, f.file_id),
           v.review_id, v.body, v.stars, w.display_name
    from fans.store_report r join fans.member m on m.member_id = r.member_id
    left join fans.store_review v on v.review_id = r.review_id and v.status = 'shown'
    left join fans.member w on w.member_id = v.member_id
    where r.status = 'open' and fans.fn_public_admin_can(p_actor_id, 'business')
    order by r.created_at, r.report_id;
$$;

create or replace function fans.fn_public_trust_admin_event_list(p_actor_id uuid, p_limit integer)
returns table (store_id bigint, name text, action text, note text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select e.store_id, s.name, e.action, e.note, e.created_at
    from fans.store_trust_event e join fans.store s on s.store_id = e.store_id
    where fans.fn_public_admin_can(p_actor_id, 'business') order by e.event_id desc limit p_limit;
$$;

-- p_action: ask (a message went to the owner), notice, unnotice, suspend or close (p_last_report: the newest one the
-- admin saw, so that a report that came in since stays open).
create or replace function fans.fn_public_trust_admin_case_act(p_actor_id uuid, p_store_id bigint, p_action text,
    p_text text, p_last_report bigint, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v text := nullif(btrim(p_text), '');
begin
    if not fans.fn_public_admin_can(p_actor_id, 'business') then return 'not_allowed'; end if;
    if not exists (select from fans.store s where s.store_id = p_store_id) then return 'not_found'; end if;
    case p_action
        when 'ask' then if v is null then return 'invalid'; end if;
        when 'notice' then
            insert into fans.store_notice as n (store_id, body, posted_at, posted_by) values (p_store_id, v, p_now, p_actor_id)
            on conflict (store_id) do update set body = excluded.body, posted_at = excluded.posted_at, posted_by = excluded.posted_by;
        when 'unnotice' then
            delete from fans.store_notice n where n.store_id = p_store_id;
            if not found then return 'not_found'; end if;
        when 'suspend' then return fans.trust_suspend(p_actor_id, p_store_id, p_now);
        when 'close' then
            update fans.store_report r set status = 'closed', closed_at = p_now, closed_by = p_actor_id
            where r.store_id = p_store_id and r.status = 'open' and r.report_id <= p_last_report;
            if not found then return 'not_found'; end if;
        else return 'invalid';
    end case;
    perform fans.trust_note(p_store_id, p_actor_id, 'report.' || p_action, v, p_now);
    return 'ok';
end $$;

create or replace function fans.trust_suspend(p_actor_id uuid, p_store_id bigint, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v text := fans.fn_public_admin_business_status_set(p_actor_id, p_store_id, 'suspended', p_now);
begin
    if v = 'ok' then perform fans.trust_note(p_store_id, p_actor_id, 'report.suspend', null, p_now); end if;
    return v;
end $$;

-- p_tab: waiting (to read), disputes (an owner asked to check) or shown (the latest on the site).
create or replace function fans.fn_public_trust_admin_review_list(p_actor_id uuid, p_tab text, p_review_id bigint, p_limit integer)
returns table (review_id bigint, store_id bigint, store_name text, status text, stars smallint, bought text, bought_on date,
    body text, created_at timestamptz, updated_at timestamptz, receipt_checked boolean, receipt_file uuid, reply text, dispute text, dispute_text text,
    dispute_state text, disputed_at timestamptz, reviewer text, reviewer_email text, reviewer_lang text,
    reviewer_since timestamptz, reviewer_reviews integer, owner_name text, owner_email text, owner_lang text)
language sql stable security definer set search_path = '' as $$
    select r.review_id, r.store_id, s.name, r.status, r.stars, r.bought, r.bought_on, r.body, r.created_at, r.updated_at, r.receipt_checked,
           (select f.file_id from fans.store_private_file f where f.review_id = r.review_id), r.reply,
           r.dispute, r.dispute_text, r.dispute_state, r.disputed_at, m.display_name, m.email, m.lang, m.created_at,
           (select count(*)::integer from fans.store_review x where x.member_id = r.member_id), o.display_name, o.email, o.lang
    from fans.store_review r join fans.store s on s.store_id = r.store_id
    join fans.member m on m.member_id = r.member_id join fans.member o on o.member_id = s.member_id
    where fans.fn_public_admin_can(p_actor_id, 'business') and (p_review_id is null or r.review_id = p_review_id)
      and case p_tab when 'waiting' then r.status = 'waiting'
                     when 'disputes' then r.status = 'shown' and r.dispute_state in ('open', 'asked')
                     when 'shown' then r.status = 'shown' and coalesce(r.dispute_state, 'kept') = 'kept'
                     else p_review_id is not null end
    order by case when p_tab = 'disputes' then r.dispute_state end desc,
             case when p_tab = 'shown' then r.review_id end desc, r.updated_at, r.review_id
    limit p_limit;
$$;

-- p_action: show or refuse (a waiting review), keep or ask (the owner asked to check it), remove, unreply (takes the
-- owner's reply away). p_reason: the rule it breaks. The receipt is deleted once the team has decided.
create or replace function fans.fn_public_trust_admin_review_decide(p_actor_id uuid, p_review_id bigint, p_updated_at timestamptz,
    p_action text, p_receipt_ok boolean, p_reason text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare r fans.store_review; v_receipt boolean;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'business') then return 'not_allowed'; end if;
    select * into r from fans.store_review x where x.review_id = p_review_id for update;
    if r.review_id is null then return 'not_found'; end if;
    if r.updated_at <> p_updated_at then return 'changed'; end if;
    if p_action in ('refuse', 'remove') and coalesce(p_reason, '') not in ('customer', 'other_business', 'private', 'competitor')
        then return 'invalid'; end if;
    if not coalesce(case p_action when 'show' then r.status = 'waiting' when 'refuse' then r.status = 'waiting'
            when 'keep' then r.status = 'shown' and r.dispute_state in ('open', 'asked')
            when 'ask' then r.status = 'shown' and r.dispute_state = 'open'
            when 'remove' then r.status = 'shown' when 'unreply' then r.reply is not null end, false) then return 'invalid'; end if;
    v_receipt := exists (select from fans.store_private_file f where f.review_id = r.review_id);
    if p_action = 'unreply' then
        update fans.store_review x set reply = null, replied_at = null where x.review_id = r.review_id;
    elsif p_action = 'ask' then
        update fans.store_review x set dispute_state = 'asked' where x.review_id = r.review_id;
    else
        update fans.store_review x set decided_at = p_now, decided_by = p_actor_id,
            status = case p_action when 'refuse' then 'refused' when 'remove' then 'removed' else 'shown' end,
            decision_reason = case when p_action in ('refuse', 'remove') then p_reason end,
            receipt_checked = x.receipt_checked or (v_receipt and p_receipt_ok and p_action in ('show', 'keep')),
            dispute_state = case when p_action = 'keep' then 'kept' else x.dispute_state end
        where x.review_id = r.review_id;
        delete from fans.store_private_file f where f.review_id = r.review_id;
    end if;
    perform fans.trust_note(r.store_id, p_actor_id, 'review.' || p_action, p_reason, p_now);
    return 'ok';
end $$;

create or replace function fans.fn_public_trust_admin_file(p_actor_id uuid, p_file_id uuid)
returns table (content bytea, file_type text)
language sql stable security definer set search_path = '' as $$
    select f.content, f.file_type from fans.store_private_file f
    where f.file_id = p_file_id and fans.fn_public_admin_can(p_actor_id, 'business');
$$;

-- ---- A fan's download of their data ------------------------------------------------------------------
-- As in 010, with their reviews, reports and badge requests.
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
                    'photo_count', (select count(*) from fans.store_photo p where p.store_id = s.store_id),
                    'badge_requests', coalesce((select jsonb_agg(jsonb_build_object('status', q.status, 'phone', q.phone,
                            'best_time', q.best_time, 'place', q.place_kind, 'business', q.business_kind, 'message', q.message,
                            'created_at', q.created_at) order by q.request_id)
                        from fans.store_badge_request q where q.store_id = s.store_id), '[]'::jsonb))
            order by s.created_at) from fans.store s where s.member_id = m.member_id), '[]'::jsonb),
        'business_reviews', coalesce((select jsonb_agg(jsonb_build_object('store_id', v.store_id, 'stars', v.stars, 'bought', v.bought,
                'bought_on', v.bought_on, 'body', v.body, 'status', v.status, 'created_at', v.created_at) order by v.created_at)
            from fans.store_review v where v.member_id = m.member_id), '[]'::jsonb),
        'business_reports', coalesce((select jsonb_agg(jsonb_build_object('store_id', v.store_id, 'reason', v.reason, 'details', v.details,
                'status', v.status, 'created_at', v.created_at) order by v.created_at)
            from fans.store_report v where v.member_id = m.member_id), '[]'::jsonb),
        'sign_ins', coalesce((select jsonb_agg(jsonb_build_object('created_at', k.created_at, 'expires_at', k.expires_at,
                'revoked_at', k.revoked_at, 'ip', k.ip, 'user_agent', k.user_agent) order by k.created_at)
            from fans.refresh_token k where k.member_id = m.member_id), '[]'::jsonb),
        'activity_log', coalesce((select jsonb_agg(jsonb_build_object('event', a.event, 'at', a.created_at, 'ip', a.ip,
                'user_agent', a.user_agent) order by a.created_at)
            from fans.audit_log a where a.member_id = m.member_id), '[]'::jsonb))
    from fans.member m where m.member_id = p_member_id;
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig, p.proname as name
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_trust\_%' or p.proname like 'trust\_%'
            or p.proname = 'fn_public_fan_member_export')
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if f.name like 'fn\_public\_%' and exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.store_badge, fans.store_badge_request, fans.store_review, fans.store_report, fans.store_notice,
            fans.store_trust_event, fans.store_private_file from anon, authenticated;
    end if;
end $$;

commit;
