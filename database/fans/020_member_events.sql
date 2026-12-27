-- Members' own events: a signed-in member (personal or business account) submits an upcoming event (a concert,
-- show, festival or cultural event) from their account. It is written to public.tevent / public.tevent_localized
-- with review_status 'pending', the same way the admin portal saves "for review", so it waits in the admin Events
-- queue and goes on the public site only when an admin publishes it. Any change by the member sends it back to
-- review. fans.member_event records which member submitted which event (no foreign key on public.tevent, which
-- belongs to the shared site). The admin event list and editor now show the member as the author.
-- Requires 016_admin_events.sql. Additive only: one new table and new functions in the "fans" schema, plus the
-- two admin functions from 016 redefined with the same signatures. Safe to run twice.
-- Rollback: database/fans/020_member_events.down.sql

begin;

create table if not exists fans.member_event (
    event_id   bigint primary key,
    member_id  uuid not null references fans.member (member_id) on delete cascade,
    created_at timestamptz not null default now()
);
create index if not exists member_event_member on fans.member_event (member_id, created_at desc);
revoke all on fans.member_event from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        execute 'revoke all on fans.member_event from anon, authenticated';
    end if;
end $$;

-- The member's events, newest first, with their state ('pending', 'live', 'offline'); removed ones are left out.
create or replace function fans.fn_public_member_event_list(p_member_id uuid)
returns table (event_id bigint, site_id integer, kind text, state text, date_start date, date_end date, title text,
               summary text, media_url text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, coalesce(e.site_id, 0)::integer, coalesce(lower(e.object_category), 'event')::text,
           fans.fn_public_admin_event_state(e.event_status, e.review_status), e.event_date_start::date,
           e.event_date_end::date, t.el_title::text, t.el_short_description::text,
           nullif(btrim(e.event_media_content), '')::text, me.created_at
    from fans.member_event me
    join public.tevent e on e.event_id = me.event_id
    left join lateral (
        select x.el_title, x.el_short_description from public.tevent_localized x where x.event_id = e.event_id
        order by coalesce(x.is_original_version, false) desc, x.el_id limit 1) t on true
    where me.member_id = p_member_id
      and fans.fn_public_admin_event_state(e.event_status, e.review_status) <> 'removed'
    order by me.created_at desc
    limit 200;
$$;

-- One of the member's events, in the language it was written in. No row when it isn't theirs or was removed.
create or replace function fans.fn_public_member_event_item(p_member_id uuid, p_event_id bigint)
returns table (event_id bigint, site_id integer, kind text, state text, date_start date, date_end date, lang text,
               title text, summary text, body text, action_text text, action_url text, media_url text)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, coalesce(e.site_id, 0)::integer, coalesce(lower(e.object_category), 'event')::text,
           fans.fn_public_admin_event_state(e.event_status, e.review_status), e.event_date_start::date,
           e.event_date_end::date, t.el_lang::text, t.el_title::text, t.el_short_description::text,
           t.el_description::text, t.el_action_text::text, nullif(btrim(e.event_action_url), '')::text,
           nullif(btrim(e.event_media_content), '')::text
    from fans.member_event me
    join public.tevent e on e.event_id = me.event_id
    left join lateral (
        select x.* from public.tevent_localized x where x.event_id = e.event_id
        order by coalesce(x.is_original_version, false) desc, x.el_id limit 1) t on true
    where me.member_id = p_member_id and me.event_id = p_event_id
      and fans.fn_public_admin_event_state(e.event_status, e.review_status) <> 'removed';
$$;

-- Submits (p_event_id null) or changes one of the member's events; either way it awaits review.
-- p_kind: 'event' (concert, show, party, festival) or 'cultural'. p_set_media: false keeps the current image.
-- Returns the event id and 'ok', or null and 'not_allowed' (no active member) / 'not_found' / 'too_many' / 'invalid'.
create or replace function fans.fn_public_member_event_save(p_member_id uuid, p_event_id bigint, p_site_id integer,
    p_kind text, p_date_start date, p_date_end date, p_lang text, p_title text, p_summary text, p_body text,
    p_action_text text, p_action_url text, p_set_media boolean, p_media_url text, p_now timestamptz)
returns table (event_id bigint, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id bigint := p_event_id;
    v_site smallint := coalesce(p_site_id, 0)::smallint;
    v_today date := (p_now at time zone 'utc')::date;
begin
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then
        return query select null::bigint, 'not_allowed'::text; return;
    end if;
    if p_kind not in ('event', 'cultural')
       or p_lang not in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')
       or nullif(btrim(p_title), '') is null or length(btrim(p_title)) > 200
       or nullif(btrim(p_summary), '') is null or length(btrim(p_summary)) > 400
       or length(coalesce(p_body, '')) > 6000 or length(coalesce(p_action_text, '')) > 60
       or length(coalesce(p_action_url, '')) > 500 or length(coalesce(p_media_url, '')) > 500
       or p_date_start is null or p_date_start < v_today or p_date_start > v_today + 730
       or (p_date_end is not null and (p_date_end < p_date_start or p_date_end > p_date_start + 90))
       or (v_site <> 0 and not exists (select from public.tsite s where s.site_id = v_site)) then
        return query select null::bigint, 'invalid'::text; return;
    end if;

    if v_id is null then
        if (select count(*) from fans.member_event me join public.tevent e on e.event_id = me.event_id
            where me.member_id = p_member_id
              and fans.fn_public_admin_event_state(e.event_status, e.review_status) = 'pending') >= 10
           or (select count(*) from fans.member_event me
               where me.member_id = p_member_id and me.created_at > p_now - interval '1 day') >= 10 then
            return query select null::bigint, 'too_many'::text; return;
        end if;
        insert into public.tevent (site_id, event_status, review_status, event_is_breaking, event_date_start,
                                   event_date_end, object_category, event_media, event_media_content, event_action_url,
                                   event_date_day, event_date_month, created_at)
        values (v_site, 'ac', 'pending', false, p_date_start, p_date_end, p_kind,
                case when p_set_media and p_media_url is not null then 'image' end,
                case when p_set_media then p_media_url end, nullif(btrim(p_action_url), ''),
                extract(day from p_date_start)::smallint, extract(month from p_date_start)::smallint, p_now)
        returning tevent.event_id into v_id;
        insert into public.tevent_localized (site_id, event_id, el_lang, el_title, el_short_description, el_description,
                                             el_action_text, is_original_version, created_at)
        values (v_site, v_id, p_lang, btrim(p_title), btrim(p_summary), nullif(btrim(coalesce(p_body, '')), ''),
                nullif(btrim(coalesce(p_action_text, '')), ''), true, p_now);
        insert into fans.member_event (event_id, member_id, created_at) values (v_id, p_member_id, p_now);
        return query select v_id, 'ok'::text; return;
    end if;

    if not exists (select from fans.member_event me join public.tevent e on e.event_id = me.event_id
                   where me.member_id = p_member_id and me.event_id = v_id
                     and fans.fn_public_admin_event_state(e.event_status, e.review_status) <> 'removed') then
        return query select null::bigint, 'not_found'::text; return;
    end if;
    update public.tevent e set
        site_id = v_site, object_category = p_kind, event_date_start = p_date_start, event_date_end = p_date_end,
        event_date_day = extract(day from p_date_start)::smallint,
        event_date_month = extract(month from p_date_start)::smallint,
        event_action_url = nullif(btrim(p_action_url), ''),
        event_media = case when p_set_media then case when p_media_url is not null then 'image' end else e.event_media end,
        event_media_content = case when p_set_media then p_media_url else e.event_media_content end,
        event_status = 'ac', review_status = 'pending'
    where e.event_id = v_id;
    -- The member's text replaces every language: the other languages are translated again once it is published.
    delete from public.tevent_localized x where x.event_id = v_id;
    insert into public.tevent_localized (site_id, event_id, el_lang, el_title, el_short_description, el_description,
                                         el_action_text, is_original_version, created_at)
    values (v_site, v_id, p_lang, btrim(p_title), btrim(p_summary), nullif(btrim(coalesce(p_body, '')), ''),
            nullif(btrim(coalesce(p_action_text, '')), ''), true, p_now);
    return query select v_id, 'ok'::text;
end $$;

-- The member withdraws one of their events: it leaves the site and their list (state 'removed').
create or replace function fans.fn_public_member_event_withdraw(p_member_id uuid, p_event_id bigint)
returns boolean language sql security definer set search_path = '' as $$
    with gone as (
        update public.tevent e set event_status = 'deleted', review_status = 'deleted'
        where e.event_id = p_event_id
          and exists (select from fans.member_event me where me.event_id = p_event_id and me.member_id = p_member_id)
        returning e.event_id)
    select exists (select from gone);
$$;

-- The admin list and editor show the member who submitted an event as its author.
create or replace function fans.fn_public_admin_event_list(p_state text, p_site_id integer, p_kind text, p_pattern text,
    p_from date, p_to date, p_limit integer, p_offset integer)
returns table (event_id bigint, site_id integer, site_name text, kind text, show_title text, title text,
               original_lang text, langs text[], date_start date, date_end date, hero_date date, state text,
               author_name text, created_at timestamptz, media_url text, total bigint)
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, coalesce(e.site_id, 0)::integer, coalesce(btrim(s.site_name), 'General')::text,
           coalesce(lower(e.object_category), 'event')::text, sh.show_title::text, t.el_title::text, t.el_lang::text,
           (select coalesce(array_agg(distinct x.el_lang order by x.el_lang), '{}')::text[]
            from public.tevent_localized x where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null),
           e.event_date_start::date, e.event_date_end::date, e.hero_date,
           fans.fn_public_admin_event_state(e.event_status, e.review_status),
           coalesce(nullif(btrim(p.display_name), ''), nullif(btrim(m.display_name), '') || ' (member)', m.email || ' (member)')::text, e.created_at, nullif(btrim(e.event_media_content), '')::text,
           count(*) over ()
    from public.tevent e
    left join public.tsite s on s.site_id = e.site_id
    left join public.tprofile p on p.id = e.author_id
    left join fans.member_event me on me.event_id = e.event_id
    left join fans.member m on m.member_id = me.member_id
    left join public.tshow sh on lower(e.object_category) = 'show' and sh.show_id = e.object_category_id
    left join lateral (
        select x.el_title, x.el_lang from public.tevent_localized x
        where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
        order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1) t on true
    where (p_state is null or fans.fn_public_admin_event_state(e.event_status, e.review_status) = p_state)
      and (p_site_id is null or p_site_id = -1 or coalesce(e.site_id, 0) = p_site_id)
      and (p_kind is null or coalesce(lower(e.object_category), 'event') = p_kind)
      and (p_pattern is null or exists (select from public.tevent_localized x
                                        where x.event_id = e.event_id and x.el_title ilike p_pattern))
      and (p_from is null or e.event_date_start >= p_from)
      and (p_to is null or e.event_date_start < p_to + 1)
    order by e.event_date_start desc nulls last, e.event_id desc
    limit greatest(p_limit, 0) offset greatest(p_offset, 0);
$$;

create or replace function fans.fn_public_admin_event_item(p_event_id bigint, p_lang text)
returns table (event_id bigint, site_id integer, kind text, show_id integer, state text, date_start date, date_end date,
               hero_date date, media_url text, action_url text, x_url text, instagram_url text, facebook_url text,
               tiktok_url text, author_name text, created_at timestamptz, lang text, title text, summary text,
               body text, action_text text, original_lang text, langs text[])
language sql stable security definer set search_path = '' as $$
    select e.event_id::bigint, coalesce(e.site_id, 0)::integer, coalesce(lower(e.object_category), 'event')::text,
           case when lower(e.object_category) = 'show' then e.object_category_id end::integer,
           fans.fn_public_admin_event_state(e.event_status, e.review_status),
           e.event_date_start::date, e.event_date_end::date, e.hero_date,
           nullif(btrim(e.event_media_content), '')::text, nullif(btrim(e.event_action_url), '')::text,
           nullif(btrim(e.event_x_url), '')::text, nullif(btrim(e.event_instagram_url), '')::text,
           nullif(btrim(e.event_facebook_url), '')::text, nullif(btrim(e.event_tiktok_url), '')::text,
           coalesce(nullif(btrim(p.display_name), ''), nullif(btrim(m.display_name), '') || ' (member)', m.email || ' (member)')::text, e.created_at,
           l.el_lang::text, l.el_title::text, l.el_short_description::text, l.el_description::text, l.el_action_text::text,
           o.el_lang::text,
           (select coalesce(array_agg(distinct x.el_lang order by x.el_lang), '{}')::text[]
            from public.tevent_localized x where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null)
    from public.tevent e
    left join public.tprofile p on p.id = e.author_id
    left join fans.member_event me on me.event_id = e.event_id
    left join fans.member m on m.member_id = me.member_id
    left join lateral (
        select x.el_lang from public.tevent_localized x where x.event_id = e.event_id
        order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1) o on true
    left join lateral (
        select x.* from public.tevent_localized x where x.event_id = e.event_id
        order by (x.el_lang = p_lang) desc, (x.el_lang = o.el_lang) desc, x.el_id limit 1) l on true
    where e.event_id = p_event_id;
$$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_member_event_list', 'fn_public_member_event_item',
            'fn_public_member_event_save', 'fn_public_member_event_withdraw', 'fn_public_admin_event_list',
            'fn_public_admin_event_item')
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
