-- Short links for QR codes: owners make them at /admin/qr-codes, and /go/{code} counts the scan and opens the page.
-- A printed code never changes; where it leads can. Scans are counted per day, with nothing about who scanned.
-- Requires 012_admin.sql and 027_translation.sql (fn_public_admin_is_owner). Additive only: two new tables and new
-- functions in the "fans" schema, so the site's previous version keeps working: run it BEFORE deploying the version that
-- uses it. Safe to run twice. Rollback: database/fans/035_short_links.down.sql

begin;

create table if not exists fans.short_link (
    code        text primary key check (code ~ '^[a-z0-9]{4,20}$'),
    kind        text not null check (kind in ('event', 'contest', 'playlist', 'business', 'app', 'page')),
    target_id   bigint,
    path        text check (path ~ '^/[^/\\]' and length(path) <= 500),   -- kind 'page': an address on this site
    title       text not null check (length(btrim(title)) between 1 and 300),
    -- Where it is printed or shown, in the owner's words: "Poster at the club".
    place       text check (length(btrim(place)) between 1 and 80),
    created_by  uuid not null,
    created_at  timestamptz not null,
    updated_at  timestamptz not null,
    check ((kind in ('event', 'contest', 'playlist', 'business')) = (target_id is not null)),
    check ((kind = 'page') = (path is not null))
);

create table if not exists fans.short_link_day (
    code   text not null references fans.short_link (code) on delete cascade,
    day    date not null,          -- UTC
    scans  integer not null check (scans > 0),
    primary key (code, day)
);

alter table fans.short_link     enable row level security;
alter table fans.short_link_day enable row level security;
revoke all on fans.short_link, fans.short_link_day from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        execute 'revoke all on fans.short_link, fans.short_link_day from anon, authenticated';
    end if;
end $$;

-- Where a code leads. Counts one scan when p_count is true.
create or replace function fans.fn_public_short_link_open(p_code text, p_count boolean, p_now timestamptz)
returns table (kind text, target_id bigint, path text)
language plpgsql security definer set search_path = '' as $$
begin
    if p_count then
        insert into fans.short_link_day as d (code, day, scans)
        select l.code, (p_now at time zone 'UTC')::date, 1 from fans.short_link l where l.code = p_code
        on conflict on constraint short_link_day_pkey do update set scans = d.scans + 1;
    end if;
    return query select l.kind, l.target_id, l.path from fans.short_link l where l.code = p_code;
end $$;

-- Every code, or one, newest first. Empty unless the caller is an owner.
create or replace function fans.fn_public_admin_short_link_list(p_actor_id uuid, p_code text, p_now timestamptz)
returns table (code text, kind text, target_id bigint, path text, title text, place text, created_at timestamptz,
               scans bigint, scans_30 bigint, last_day date)
language sql stable security definer set search_path = '' as $$
    select l.code, l.kind, l.target_id, l.path, l.title, l.place, l.created_at,
           coalesce(sum(d.scans), 0)::bigint,
           coalesce(sum(d.scans) filter (where d.day > (p_now at time zone 'UTC')::date - 30), 0)::bigint, max(d.day)
    from fans.short_link l left join fans.short_link_day d on d.code = l.code
    where (p_code is null or l.code = p_code) and fans.fn_public_admin_is_owner(p_actor_id)
    group by l.code
    order by l.created_at desc, l.code;
$$;

create or replace function fans.fn_public_admin_short_link_days(p_actor_id uuid, p_code text, p_from date)
returns table (day date, scans integer)
language sql stable security definer set search_path = '' as $$
    select d.day, d.scans from fans.short_link_day d
    where d.code = p_code and d.day >= p_from and fans.fn_public_admin_is_owner(p_actor_id)
    order by d.day;
$$;

-- Makes a code (p_new), or changes where an existing one leads. Returns ok, not_allowed, taken or not_found.
create or replace function fans.fn_public_admin_short_link_save(p_actor_id uuid, p_code text, p_new boolean, p_kind text,
    p_target_id bigint, p_path text, p_title text, p_place text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    if p_new then
        insert into fans.short_link (code, kind, target_id, path, title, place, created_by, created_at, updated_at)
        values (p_code, p_kind, p_target_id, p_path, p_title, p_place, p_actor_id, p_now, p_now)
        on conflict (code) do nothing;
        return case when found then 'ok' else 'taken' end;
    end if;
    update fans.short_link l set kind = p_kind, target_id = p_target_id, path = p_path, title = p_title, place = p_place, updated_at = p_now
    where l.code = p_code;
    return case when found then 'ok' else 'not_found' end;
end $$;

create or replace function fans.fn_public_admin_short_link_delete(p_actor_id uuid, p_code text)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    delete from fans.short_link l where l.code = p_code;
    return case when found then 'ok' else 'not_found' end;
end $$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_short\_link\_%' or p.proname like 'fn\_public\_admin\_short\_link\_%')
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
