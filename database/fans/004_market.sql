-- Kreyol Music marketplace: partner stores listed on the site, each linking to its own shop.
-- Requires 001_fans_schema.sql (a store belongs to a fan account). Additive only: touches no table
-- outside the "fans" schema. Safe to run twice. Rollback: database/fans/004_market.down.sql
--
-- Owner's rules: one account may own many stores; a store may belong to one culture (site_id) or to
-- all of them (site_id = 0); a new store waits for an admin's approval; once approved it is free for
-- 6 months, then $30 a month. A store whose free period and paid time are both over is hidden, not deleted.

begin;

create table if not exists fans.store (
    store_id             bigint generated always as identity primary key,
    member_id            uuid not null references fans.member (member_id) on delete cascade,
    site_id              integer not null default 0,
    name                 text not null,
    tagline              text,
    description          text,
    shop_url             text not null,
    logo                 bytea,
    logo_type            text,
    status               text not null default 'pending',
    monthly_price_cents  integer not null default 3000,
    created_at           timestamptz not null default now(),
    updated_at           timestamptz not null default now(),
    approved_at          timestamptz,
    approved_by          uuid references fans.member (member_id) on delete set null,
    trial_ends_at        timestamptz,
    paid_until           timestamptz,
    payment_ref          text,
    constraint store_status check (status in ('pending', 'active', 'suspended')),
    constraint store_site check (site_id >= 0),
    constraint store_name_len check (length(btrim(name)) between 2 and 80),
    constraint store_tagline_len check (tagline is null or length(tagline) <= 160),
    constraint store_description_len check (description is null or length(description) <= 2000),
    constraint store_shop_url check (shop_url ~ '^https://[^\s/$.?#][^\s]*$' and length(shop_url) <= 500),
    constraint store_logo check ((logo is null) = (logo_type is null)
        and (logo is null or octet_length(logo) <= 524288)
        and (logo_type is null or logo_type in ('image/png', 'image/jpeg', 'image/webp')))
);
create index if not exists store_member on fans.store (member_id);
create index if not exists store_status_site on fans.store (status, site_id);

-- One row per visitor sent to a store, so owners can see what the listing brings them.
create table if not exists fans.store_click (
    click_id    bigint generated always as identity primary key,
    store_id    bigint not null references fans.store (store_id) on delete cascade,
    lang        text not null,
    clicked_at  timestamptz not null default now()
);
create index if not exists store_click_store on fans.store_click (store_id, clicked_at desc);

alter table fans.store       enable row level security;
alter table fans.store_click enable row level security;
revoke all on fans.store, fans.store_click from public, anon, authenticated;

-- ---- Functions --------------------------------------------------------------------------------

-- A store is listed when an admin approved it and its free period or paid time is not over.
create or replace function fans.fn_public_market_is_listed(p_status text, p_trial_ends_at timestamptz,
    p_paid_until timestamptz, p_now timestamptz)
returns boolean language sql immutable security definer set search_path = '' as $$
    select p_status = 'active' and p_now < greatest(coalesce(p_trial_ends_at, '-infinity'), coalesce(p_paid_until, '-infinity'));
$$;

-- Listed stores, newest first. p_site_id null = every store; otherwise that culture's stores plus
-- the ones for all cultures (site_id 0).
create or replace function fans.fn_public_market_store_list(p_site_id integer, p_now timestamptz,
    p_limit integer, p_offset integer)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at
    from fans.store s
    where fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
    order by s.approved_at desc, s.store_id desc
    limit greatest(least(p_limit, 200), 0) offset greatest(p_offset, 0);
$$;

-- One listed store chosen at random for the "Partner store" banner.
create or replace function fans.fn_public_market_store_featured(p_site_id integer, p_now timestamptz)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz)
language sql volatile security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at
    from fans.store s
    where fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
    order by random() limit 1;
$$;

-- One store with everything about it. The app shows it to the public only when is_listed, and to
-- its owner and admins always.
create or replace function fans.fn_public_market_store_item(p_store_id bigint, p_now timestamptz)
returns table (store_id bigint, member_id uuid, site_id integer, name text, tagline text, description text,
    shop_url text, has_logo boolean, status text, monthly_price_cents integer, created_at timestamptz,
    updated_at timestamptz, approved_at timestamptz, trial_ends_at timestamptz, paid_until timestamptz,
    is_listed boolean, click_count bigint)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.member_id, s.site_id, s.name, s.tagline, s.description, s.shop_url, s.logo is not null,
           s.status, s.monthly_price_cents, s.created_at, s.updated_at, s.approved_at, s.trial_ends_at, s.paid_until,
           fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now),
           (select count(*) from fans.store_click c where c.store_id = s.store_id)
    from fans.store s where s.store_id = p_store_id;
$$;

-- An owner's stores, newest first.
create or replace function fans.fn_public_market_store_mine(p_member_id uuid, p_now timestamptz)
returns table (store_id bigint, member_id uuid, site_id integer, name text, tagline text, description text,
    shop_url text, has_logo boolean, status text, monthly_price_cents integer, created_at timestamptz,
    updated_at timestamptz, approved_at timestamptz, trial_ends_at timestamptz, paid_until timestamptz,
    is_listed boolean, click_count bigint)
language sql stable security definer set search_path = '' as $$
    select i.* from fans.store s, fans.fn_public_market_store_item(s.store_id, p_now) i
    where s.member_id = p_member_id order by s.store_id desc;
$$;

create or replace function fans.fn_public_market_store_logo(p_store_id bigint)
returns table (logo bytea, logo_type text, updated_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select s.logo, s.logo_type, s.updated_at from fans.store s where s.store_id = p_store_id and s.logo is not null;
$$;

-- Creates a store (p_store_id null) or updates one the member owns. p_logo null keeps the current
-- logo; p_remove_logo clears it. Returns the store id, or null when the member doesn't own it.
create or replace function fans.fn_public_market_store_save(p_store_id bigint, p_member_id uuid, p_site_id integer,
    p_name text, p_tagline text, p_description text, p_shop_url text, p_logo bytea, p_logo_type text,
    p_remove_logo boolean, p_now timestamptz)
returns bigint language plpgsql security definer set search_path = '' as $$
declare v_id bigint;
begin
    if p_store_id is null then
        insert into fans.store (member_id, site_id, name, tagline, description, shop_url, logo, logo_type, created_at, updated_at)
        values (p_member_id, p_site_id, p_name, p_tagline, p_description, p_shop_url, p_logo, p_logo_type, p_now, p_now)
        returning store_id into v_id;
    else
        update fans.store set site_id = p_site_id, name = p_name, tagline = p_tagline, description = p_description,
            shop_url = p_shop_url,
            logo = case when p_logo is not null then p_logo when p_remove_logo then null else logo end,
            logo_type = case when p_logo is not null then p_logo_type when p_remove_logo then null else logo_type end,
            updated_at = p_now
        where store_id = p_store_id and member_id = p_member_id
        returning store_id into v_id;
    end if;
    return v_id;
end $$;

-- Counts a visitor sent to a listed store and returns its shop link (null when it isn't listed).
create or replace function fans.fn_public_market_store_visit(p_store_id bigint, p_lang text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v_url text;
begin
    select s.shop_url into v_url from fans.store s
    where s.store_id = p_store_id and fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now);
    if v_url is not null then
        insert into fans.store_click (store_id, lang, clicked_at) values (p_store_id, p_lang, p_now);
    end if;
    return v_url;
end $$;

-- Stores for the admins' list, with the owner's name and email.
create or replace function fans.fn_public_market_moderation_list(p_status text, p_now timestamptz, p_limit integer)
returns table (store_id bigint, site_id integer, name text, tagline text, shop_url text, has_logo boolean,
    status text, created_at timestamptz, trial_ends_at timestamptz, paid_until timestamptz, is_listed boolean,
    click_count bigint, owner_name text, owner_email text)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.shop_url, s.logo is not null, s.status, s.created_at,
           s.trial_ends_at, s.paid_until, fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now),
           (select count(*) from fans.store_click c where c.store_id = s.store_id), m.display_name, m.email
    from fans.store s join fans.member m on m.member_id = s.member_id
    where s.status = p_status
    order by s.created_at desc limit greatest(least(p_limit, 500), 0);
$$;

-- Approves (active), suspends or resets a store. The first approval starts the 6 free months.
-- The app checks the admin's role before calling. True when the store exists.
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
    return n = 1;
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname like 'fn\_public\_market\_%'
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
