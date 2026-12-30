-- Better events: where an event takes place, "I'm going", and an email reminder the day before.
-- The place is kept in fans.event_place, not in public.tevent, because that table belongs to the shared site.
-- Requires 016_admin_events.sql and 020_member_events.sql. Additive only: two new tables and new functions in the
-- "fans" schema; nothing existing is changed, so it can be applied before the site version that uses it.
-- Safe to run twice. Rollback: database/fans/024_event_place_going.down.sql

begin;

create table if not exists fans.event_place (
    event_id     bigint primary key,
    is_online    boolean not null default false,
    venue        text check (length(venue) <= 120),
    address      text check (length(address) <= 200),
    city         text check (length(city) <= 80),
    country_code text check (country_code ~ '^[A-Z]{2}$'),
    updated_at   timestamptz not null default now(),
    -- An online event has no place; any other one has at least a city and its country.
    check (case when is_online then venue is null and address is null and city is null and country_code is null
                else city is not null and country_code is not null end)
);

create table if not exists fans.event_going (
    event_id     bigint not null,
    member_id    uuid not null references fans.member (member_id) on delete cascade,
    remind       boolean not null default false,
    -- The event date the last reminder was sent for: a new date gets a new reminder.
    reminded_for date,
    created_at   timestamptz not null default now(),
    primary key (event_id, member_id)
);
create index if not exists event_going_member on fans.event_going (member_id);
create index if not exists event_going_remind on fans.event_going (event_id) where remind;

alter table fans.event_place enable row level security;
alter table fans.event_going enable row level security;
revoke all on fans.event_place, fans.event_going from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        execute 'revoke all on fans.event_place, fans.event_going from anon, authenticated';
    end if;
end $$;

-- ---- Place --------------------------------------------------------------------------------------

-- Where these events take place; events without a known place are left out.
create or replace function fans.fn_public_event_place_list(p_event_ids bigint[])
returns table (event_id bigint, is_online boolean, venue text, address text, city text, country_code text)
language sql stable security definer set search_path = '' as $$
    select p.event_id, p.is_online, p.venue, p.address, p.city, p.country_code
    from fans.event_place p where p.event_id = any (p_event_ids);
$$;

-- Writes an event's place; without a city and country (and not online) it is cleared.
-- Internal: called by the two functions below, which check who is asking.
create or replace function fans.event_place_write(p_event_id bigint, p_is_online boolean, p_venue text,
    p_address text, p_city text, p_country_code text, p_now timestamptz)
returns void language plpgsql security definer set search_path = '' as $$
begin
    if not p_is_online and (nullif(btrim(p_city), '') is null or p_country_code is null) then
        delete from fans.event_place p where p.event_id = p_event_id;
        return;
    end if;
    insert into fans.event_place as p (event_id, is_online, venue, address, city, country_code, updated_at)
    values (p_event_id, p_is_online,
            case when not p_is_online then nullif(btrim(p_venue), '') end,
            case when not p_is_online then nullif(btrim(p_address), '') end,
            case when not p_is_online then btrim(p_city) end,
            case when not p_is_online then p_country_code end, p_now)
    on conflict (event_id) do update set is_online = excluded.is_online, venue = excluded.venue,
        address = excluded.address, city = excluded.city, country_code = excluded.country_code,
        updated_at = excluded.updated_at;
end $$;

-- fn_public_member_event_save with the place: both are saved, or neither.
create or replace function fans.fn_public_member_event_place_save(p_member_id uuid, p_event_id bigint, p_site_id integer,
    p_kind text, p_date_start date, p_date_end date, p_lang text, p_title text, p_summary text, p_body text,
    p_action_text text, p_action_url text, p_set_media boolean, p_media_url text, p_is_online boolean, p_venue text,
    p_address text, p_city text, p_country_code text, p_now timestamptz)
returns table (event_id bigint, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id bigint;
    v_outcome text;
begin
    if not p_is_online and (nullif(btrim(p_city), '') is null or p_country_code is null) then
        return query select null::bigint, 'invalid'::text; return;
    end if;
    select s.event_id, s.outcome into v_id, v_outcome
    from fans.fn_public_member_event_save(p_member_id, p_event_id, p_site_id, p_kind, p_date_start, p_date_end, p_lang,
        p_title, p_summary, p_body, p_action_text, p_action_url, p_set_media, p_media_url, p_now) s;
    if v_outcome = 'ok' then
        perform fans.event_place_write(v_id, p_is_online, p_venue, p_address, p_city, p_country_code, p_now);
    end if;
    return query select v_id, v_outcome;
end $$;

-- The place from the admin event editor. False when this admin may not manage events, or there is no such event.
create or replace function fans.fn_public_admin_event_place_save(p_actor_id uuid, p_event_id bigint, p_is_online boolean,
    p_venue text, p_address text, p_city text, p_country_code text, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_can(p_actor_id, 'events')
       or not exists (select from public.tevent e where e.event_id = p_event_id) then
        return false;
    end if;
    perform fans.event_place_write(p_event_id, p_is_online, p_venue, p_address, p_city, p_country_code, p_now);
    return true;
end $$;

-- ---- I'm going ------------------------------------------------------------------------------------

-- How many fans are going, and this member's own answer (p_member_id may be null).
create or replace function fans.fn_public_event_going_state(p_member_id uuid, p_event_id bigint)
returns table (going_count bigint, is_going boolean, remind boolean)
language sql stable security definer set search_path = '' as $$
    select count(*)::bigint, coalesce(bool_or(g.member_id = p_member_id), false),
           coalesce(bool_or(g.member_id = p_member_id and g.remind), false)
    from fans.event_going g join fans.member m on m.member_id = g.member_id and m.status = 'active'
    where g.event_id = p_event_id;
$$;

-- Says a member is going (with or without a reminder), or no longer going. Only active members, and only a
-- published event that isn't over or historical. False when nothing could be done.
create or replace function fans.fn_public_event_going_set(p_member_id uuid, p_event_id bigint, p_going boolean,
    p_remind boolean, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then
        return false;
    end if;
    if not p_going then
        delete from fans.event_going g where g.member_id = p_member_id and g.event_id = p_event_id;
        return true;
    end if;
    if not exists (select from public.tevent e where e.event_id = p_event_id
                     and e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
                     and lower(coalesce(e.object_category, 'event')) <> 'historical'
                     and greatest(e.event_date_start, e.event_date_end)::date >= (p_now at time zone 'utc')::date) then
        return false;
    end if;
    insert into fans.event_going as g (event_id, member_id, remind, created_at)
    values (p_event_id, p_member_id, p_remind, p_now)
    on conflict (event_id, member_id) do update set remind = excluded.remind;
    return true;
end $$;

-- Everything a member said they are going to, soonest first, for their account page and their data download.
-- Title in p_lang, else the original. is_live: it can be opened on the site.
create or replace function fans.fn_public_event_going_mine(p_member_id uuid, p_lang text)
returns table (event_id bigint, title text, date_start date, date_end date, remind boolean, is_live boolean,
               created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, t.el_title::text, e.event_date_start::date, e.event_date_end::date, g.remind,
           coalesce(e.review_status = 'published' and lower(e.event_status) in ('ac', 'published'), false), g.created_at
    from fans.event_going g
    join public.tevent e on e.event_id = g.event_id
    left join lateral (
        select x.el_title from public.tevent_localized x
        where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
        order by (x.el_lang = p_lang) desc, coalesce(x.is_original_version, false) desc, x.el_id limit 1) t on true
    where g.member_id = p_member_id
    order by e.event_date_start, e.event_id;
$$;

-- ---- Reminders --------------------------------------------------------------------------------------

-- Takes up to p_limit reminders that are due and marks them sent, so two copies of the site never send the same one.
-- Due: the event starts tomorrow where the member lives, and it is between 9 am and 9 pm there. A member who gave
-- no time zone is taken to be in Eastern time.
create or replace function fans.fn_public_event_reminder_claim(p_now timestamptz, p_limit integer)
returns table (event_id bigint, member_id uuid, email text, lang text)
language sql volatile security definer set search_path = '' as $$
    with due as (
        select g.event_id, g.member_id, e.event_date_start::date as on_date
        from fans.event_going g
        join fans.member m on m.member_id = g.member_id and m.status = 'active'
        join public.tevent e on e.event_id = g.event_id
        cross join lateral (select p_now at time zone coalesce(m.time_zone, 'America/New_York') as at) here
        where g.remind
          and e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
          and lower(coalesce(e.object_category, 'event')) <> 'historical'
          and e.event_date_start::date = here.at::date + 1
          and extract(hour from here.at) between 9 and 20
          and g.reminded_for is distinct from e.event_date_start::date
        order by g.created_at
        limit greatest(p_limit, 0)
        for update of g skip locked),
    taken as (
        update fans.event_going g set reminded_for = due.on_date
        from due where g.event_id = due.event_id and g.member_id = due.member_id
        returning g.event_id, g.member_id)
    select t.event_id, t.member_id, m.email::text, m.lang::text
    from taken t join fans.member m on m.member_id = t.member_id;
$$;

-- Puts a reminder back when its email could not be sent, so the next round tries again.
create or replace function fans.fn_public_event_reminder_release(p_event_id bigint, p_member_id uuid)
returns void language sql security definer set search_path = '' as $$
    update fans.event_going g set reminded_for = null where g.event_id = p_event_id and g.member_id = p_member_id;
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig, p.proname as name
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('event_place_write', 'fn_public_event_place_list',
            'fn_public_member_event_place_save', 'fn_public_admin_event_place_save', 'fn_public_event_going_state',
            'fn_public_event_going_set', 'fn_public_event_going_mine', 'fn_public_event_reminder_claim',
            'fn_public_event_reminder_release')
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if f.name <> 'event_place_write' and exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
end $$;

commit;
