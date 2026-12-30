-- Kreyol Music alerts and weekly email: fans follow cultures as well as artists, see what is new from them, and can
-- ask for an email about it (one a day at most) and for a weekly email.
-- Both emails are off for every fan until they ask (Canada's anti-spam law), and off for the whole site until an owner
-- adds a mailing address and switches them on at /admin/emails. Each yes and no is kept in fans.email_consent.
-- Requires 005_follow.sql, 012_admin.sql, 026_related_question.sql and 027_translation.sql. Additive only: six new tables and new functions
-- in the "fans" schema, so the site's previous version keeps working: run it BEFORE deploying the version that uses it.
-- Safe to run twice. Rollback: database/fans/029_alerts.down.sql

begin;

create table if not exists fans.site_follow (
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    site_id     integer not null,
    created_at  timestamptz not null default now(),
    primary key (member_id, site_id)
);
create index if not exists site_follow_site on fans.site_follow (site_id);

-- When each public song, article and event was first seen on the site. Releases and articles can wait as drafts for
-- weeks, so their own dates don't say when they became public. An item is never announced twice.
create table if not exists fans.alert_item (
    kind           text not null check (kind in ('song', 'news', 'event')),
    item_id        bigint not null,
    first_seen_at  timestamptz not null,
    primary key (kind, item_id)
);
create index if not exists alert_item_seen on fans.alert_item (first_seen_at);

-- What each fan asked for. email_key is the secret in their unsubscribe links.
create table if not exists fans.email_pref (
    member_id          uuid primary key references fans.member (member_id) on delete cascade,
    email_key          uuid not null unique default gen_random_uuid(),
    alerts             boolean not null default false,
    alerts_checked_at  timestamptz,
    weekly             boolean not null default false,
    weekly_checked_at  timestamptz
);

-- Proof of consent: what the fan was shown, when, and every change of mind.
create table if not exists fans.email_consent (
    consent_id  bigint generated always as identity primary key,
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    list        text not null check (list in ('alerts', 'weekly')),
    agreed      boolean not null,
    wording     text,
    source      text not null,
    ip          inet,
    created_at  timestamptz not null
);
create index if not exists email_consent_member on fans.email_consent (member_id);

-- Counts only, to stay under the email service's daily limit: nobody's name or address.
create table if not exists fans.email_sent (
    sent_id  bigint generated always as identity primary key,
    list     text not null check (list in ('alerts', 'weekly')),
    sent_at  timestamptz not null
);
create index if not exists email_sent_at on fans.email_sent (sent_at);

create table if not exists fans.email_setting (
    only_row         boolean primary key default true check (only_row),
    enabled          boolean not null default false,
    mailing_address  text check (length(mailing_address) <= 300),
    daily_cap        integer not null default 80 check (daily_cap between 0 and 100000),
    last_run_at      timestamptz,
    last_error       text,
    last_error_at    timestamptz,
    updated_at       timestamptz,
    updated_by       uuid,
    check (not enabled or length(btrim(coalesce(mailing_address, ''))) >= 10)
);
insert into fans.email_setting (only_row) values (true) on conflict do nothing;

alter table fans.site_follow   enable row level security;
alter table fans.alert_item    enable row level security;
alter table fans.email_pref    enable row level security;
alter table fans.email_consent enable row level security;
alter table fans.email_sent    enable row level security;
alter table fans.email_setting enable row level security;
revoke all on fans.site_follow, fans.alert_item, fans.email_pref, fans.email_consent, fans.email_sent, fans.email_setting from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.site_follow, fans.alert_item, fans.email_pref, fans.email_consent, fans.email_sent, fans.email_setting
            from anon, authenticated;
    end if;
end $$;

-- ---- Following a culture ----------------------------------------------------------------------------

create or replace function fans.fn_public_follow_culture_state(p_member_id uuid, p_site_id integer)
returns table (followers bigint, following boolean)
language sql stable security definer set search_path = '' as $$
    select count(*)::bigint, coalesce(bool_or(f.member_id = p_member_id), false)
    from fans.site_follow f where f.site_id = p_site_id
$$;

-- Only active members, only active cultures. False when nothing could be done.
create or replace function fans.fn_public_follow_culture_set(p_member_id uuid, p_site_id integer, p_follow boolean, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then return false; end if;
    if p_follow then
        if not exists (select from public.tsite s where s.site_id = p_site_id and s.site_status = 'ac') then return false; end if;
        insert into fans.site_follow (member_id, site_id, created_at) values (p_member_id, p_site_id, p_now) on conflict do nothing;
    else
        delete from fans.site_follow f where f.member_id = p_member_id and f.site_id = p_site_id;
    end if;
    return true;
end $$;

create or replace function fans.fn_public_follow_culture_mine(p_member_id uuid)
returns table (site_id integer, site_name text, followed_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select s.site_id::integer, btrim(s.site_name)::text, f.created_at
    from fans.site_follow f join public.tsite s on s.site_id = f.site_id and s.site_status = 'ac'
    where f.member_id = p_member_id
    order by btrim(s.site_name)
$$;

-- ---- What is new --------------------------------------------------------------------------------------

-- Everything the public can open now, with the best date there is for it. Internal.
create or replace function fans.alert_public_items()
returns table (kind text, item_id bigint, dated timestamptz)
language sql stable security definer set search_path = '' as $$
    select 'song', t.track_id::bigint, coalesce(t.created_at at time zone 'utc', rel.created_at)
    from public.ttrack t
    join public.trelease rel on rel.release_id = t.release_id and rel.release_status = 'ac'
    join public.tlabel lb on lb.label_id = rel.label_id and lb.label_status = 'ac'
    where t.track_status = 'ac' and btrim(coalesce(t.track_title, '')) <> ''
    union all
    select 'news', n.news_id::bigint, coalesce(n.published_at, n.created_at)
    from public.tnews n where n.news_status = 'published' and n.review_status = 'published'
    union all
    select 'event', e.event_id::bigint, e.created_at
    from public.tevent e
    where e.review_status = 'published' and lower(e.event_status) in ('ac', 'published') and e.event_date_start is not null
$$;

-- What is on the site today is not news: it keeps its own date. Only the first time this script runs.
insert into fans.alert_item (kind, item_id, first_seen_at)
select p.kind, p.item_id, least(coalesce(p.dated, 'epoch'), now())
from fans.alert_public_items() p
where not exists (select from fans.alert_item)
on conflict do nothing;

-- Notes what became public since the last look. Returns how many.
create or replace function fans.fn_public_alert_scan(p_now timestamptz)
returns integer language plpgsql security definer set search_path = '' as $$
declare v_added integer;
begin
    insert into fans.alert_item (kind, item_id, first_seen_at)
    select p.kind, p.item_id, p_now from fans.alert_public_items() p
    where not exists (select from fans.alert_item i where i.kind = p.kind and i.item_id = p.item_id)
    on conflict do nothing;
    get diagnostics v_added = row_count;
    update fans.email_setting set last_run_at = p_now;
    return v_added;
end $$;

-- What became public after p_since from the artists and cultures a fan follows; with p_member_id null, everything.
-- Songs are grouped by release (item_id is the release; song_count and the first song's title and number).
-- via: the artist or culture it is there for. total: how many of this kind there are, shown or not. Artists come first,
-- then cultures, taking turns so that a busy one can't push the others out. Events that are over or historical are left out.
-- p_skip_older_than_follow: leaves out what was already there when the fan followed (for emails).
create or replace function fans.fn_public_alert_list(p_member_id uuid, p_lang text, p_since timestamptz, p_now timestamptz,
    p_per_kind integer, p_skip_older_than_follow boolean)
returns table (kind text, item_id bigint, title text, english_title text, image_url text, artists text, song_title text,
               song_number integer, song_count integer, date_start date, date_end date, via text, via_artist boolean,
               seen_at timestamptz, total integer)
language sql stable security definer set search_path = '' as $$
    with items as materialized (
        select i.kind, i.item_id, i.first_seen_at from fans.alert_item i
        where i.first_seen_at > p_since and i.first_seen_at <= p_now
    ), artist as materialized (
        select a.artist_id, btrim(a.artist_name) as name, fans.fn_public_social_plain_words(a.artist_name) as words, f.created_at
        from fans.artist_follow f join public.tartist a on a.artist_id = f.artist_id
        where f.member_id = p_member_id and public.fn_public_artist_is_public(a.artist_id)
    ), culture as materialized (
        select s.site_id, btrim(s.site_name) as name, f.created_at
        from fans.site_follow f join public.tsite s on s.site_id = f.site_id and s.site_status = 'ac'
        where f.member_id = p_member_id
    ), song as materialized (
        select i.first_seen_at, t.track_id, t.release_id::bigint as release_id, rel.site_id
        from items i
        join public.ttrack t on i.kind = 'song' and t.track_id = i.item_id
        join public.trelease rel on rel.release_id = t.release_id
        where t.track_status = 'ac' and public.fn_public_release_is_public(rel.release_id)
    ), news as materialized (
        select i.first_seen_at, n.news_id::bigint as news_id, n.site_id, n.article_subcategory_id in (4, 31) as is_music,
               (select fans.fn_public_social_plain_words(string_agg(concat_ws(' . ', x.nl_title, x.nl_short_description), ' . '))
                from public.tnews_localized x where x.news_id = n.news_id) as words
        from items i join public.tnews n on i.kind = 'news' and n.news_id = i.item_id
        where n.news_status = 'published' and n.review_status = 'published'
    ), event as materialized (
        select i.first_seen_at, e.event_id::bigint as event_id, e.site_id,
               (select fans.fn_public_social_plain_words(string_agg(concat_ws(' . ', x.el_title, x.el_short_description), ' . '))
                from public.tevent_localized x where x.event_id = e.event_id) as words
        from items i join public.tevent e on i.kind = 'event' and e.event_id = i.item_id
        where e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
          and lower(coalesce(e.object_category, 'event')) <> 'historical'
          and greatest(e.event_date_start, e.event_date_end)::date >= (p_now at time zone 'utc')::date
    ), hit as (
        select 'song' as kind, s.release_id as item_id, s.track_id, s.first_seen_at, a.name as via, true as via_artist, a.created_at as followed_at
        from song s join public.ttrackartist ta on ta.track_id = s.track_id join artist a on a.artist_id = ta.artist_id
        union all
        -- Every release is filed under Haiti, so a song counts for its artists' cultures; without artists, its release's.
        select 'song', s.release_id, s.track_id, s.first_seen_at, c.name, false, c.created_at
        from song s join culture c on
            case when exists (select from public.ttrackartist ta where ta.track_id = s.track_id and public.fn_public_artist_is_public(ta.artist_id))
                 then exists (select from public.ttrackartist ta join public.tartist a on a.artist_id = ta.artist_id
                              where ta.track_id = s.track_id and a.site_id = c.site_id and public.fn_public_artist_is_public(a.artist_id))
                 else s.site_id = c.site_id end
        union all
        -- One-word artist names are often ordinary words too, so in articles they count only under music.
        select 'news', n.news_id, null, n.first_seen_at, a.name, true, a.created_at
        from news n join artist a on strpos(n.words, a.words) > 0
            and (btrim(a.words) like '% %' or (n.is_music and length(btrim(a.words)) >= 4))
        union all
        select 'news', n.news_id, null, n.first_seen_at, c.name, false, c.created_at from news n join culture c on c.site_id = n.site_id
        union all
        select 'event', e.event_id, null, e.first_seen_at, a.name, true, a.created_at
        from event e join artist a on strpos(e.words, a.words) > 0 and length(btrim(a.words)) >= 4
        union all
        select 'event', e.event_id, null, e.first_seen_at, c.name, false, c.created_at from event e join culture c on c.site_id = e.site_id
        union all
        select 'song', s.release_id, s.track_id, s.first_seen_at, null, false, null from song s where p_member_id is null
        union all
        select 'news', n.news_id, null, n.first_seen_at, null, false, null from news n where p_member_id is null
        union all
        select 'event', e.event_id, null, e.first_seen_at, null, false, null from event e where p_member_id is null
    ), found as (
        select h.kind, h.item_id, max(h.first_seen_at) as seen_at, bool_or(h.via_artist) as via_artist,
               (array_agg(h.via order by h.via_artist desc, h.via))[1] as via,
               array_agg(distinct h.track_id) filter (where h.track_id is not null) as tracks
        from hit h
        where not p_skip_older_than_follow or h.followed_at is null or h.first_seen_at > h.followed_at
        group by h.kind, h.item_id
    ), turn as (
        select f.*, row_number() over (partition by f.kind, f.via_artist, f.via order by f.seen_at desc, f.item_id desc) as nth
        from found f
    ), placed as (
        select t.*, row_number() over (partition by t.kind order by t.via_artist desc, t.nth, t.seen_at desc, t.item_id desc) as place,
               count(*) over (partition by t.kind)::integer as total
        from turn t
    )
    select p.kind, p.item_id, d.title, d.english_title, d.image_url, d.artists, d.song_title, d.song_number,
           coalesce(cardinality(p.tracks), 0), d.date_start, d.date_end, p.via, p.via_artist, p.seen_at, p.total
    from placed p
    cross join lateral (
        select btrim(rel.release_title)::text as title, null::text as english_title, rel.release_cover_url::text as image_url,
               (select string_agg(distinct btrim(a.artist_name), ', ') from public.ttrackartist ta
                join public.tartist a on a.artist_id = ta.artist_id
                where ta.track_id = any (p.tracks) and public.fn_public_artist_is_public(a.artist_id))::text as artists,
               one.title::text as song_title, one.n::integer as song_number, null::date as date_start, null::date as date_end
        from public.trelease rel
        join lateral (select btrim(x.track_title) as title, x.track_id, row_number() over (order by x.track_id) as n
                      from public.ttrack x where x.release_id = rel.release_id and x.track_status = 'ac'
                        and btrim(coalesce(x.track_title, '')) <> '') one on one.track_id = p.tracks[1]
        where p.kind = 'song' and rel.release_id = p.item_id
        union all
        select o.nl_title, (select en.nl_title from public.tnews_localized en where en.news_id = n.news_id and en.nl_lang = 'en' limit 1),
               case when n.news_media in ('i', 'image') then n.news_media_content end, null, null, null, null, null
        from public.tnews n
        cross join lateral (select x.nl_title from public.tnews_localized x where x.news_id = n.news_id
            order by (x.nl_lang = p_lang) desc, coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id limit 1) o
        where p.kind = 'news' and n.news_id = p.item_id
        union all
        select o.el_title, (select en.el_title from public.tevent_localized en where en.event_id = e.event_id and en.el_lang = 'en' limit 1),
               case when e.event_media in ('i', 'image') then e.event_media_content end, null, null, null,
               e.event_date_start::date, e.event_date_end::date
        from public.tevent e
        cross join lateral (select x.el_title from public.tevent_localized x
            where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
            order by (x.el_lang = p_lang) desc, coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1) o
        where p.kind = 'event' and e.event_id = p.item_id) d
    where p.place <= p_per_kind
    order by array_position(array['song', 'event', 'news'], p.kind), p.place
$$;

-- ---- What a fan asked for ------------------------------------------------------------------------------

create or replace function fans.fn_public_email_pref_get(p_member_id uuid)
returns table (alerts boolean, weekly boolean)
language sql stable security definer set search_path = '' as $$
    select p.alerts, p.weekly from fans.email_pref p where p.member_id = p_member_id
$$;

-- Turns one email on or off for an active member, and keeps the proof when it changes. False for anyone else.
create or replace function fans.fn_public_email_pref_set(p_member_id uuid, p_list text, p_on boolean, p_wording text,
    p_source text, p_ip inet, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare v_pref fans.email_pref;
begin
    if p_list not in ('alerts', 'weekly')
       or not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then
        return false;
    end if;
    insert into fans.email_pref (member_id) values (p_member_id) on conflict do nothing;
    select * into v_pref from fans.email_pref p where p.member_id = p_member_id for update;
    if p_on = (case p_list when 'alerts' then v_pref.alerts else v_pref.weekly end) then return true; end if;
    if p_list = 'alerts' then
        -- From now on: nothing older is ever sent.
        update fans.email_pref p set alerts = p_on, alerts_checked_at = p_now where p.member_id = p_member_id;
    else
        update fans.email_pref p set weekly = p_on where p.member_id = p_member_id;
    end if;
    insert into fans.email_consent (member_id, list, agreed, wording, source, ip, created_at)
    values (p_member_id, p_list, p_on, p_wording, p_source, p_ip, p_now);
    return true;
end $$;

create or replace function fans.fn_public_email_pref_by_key(p_key uuid)
returns table (alerts boolean, weekly boolean)
language sql stable security definer set search_path = '' as $$
    select p.alerts, p.weekly from fans.email_pref p where p.email_key = p_key
$$;

-- The unsubscribe link: needs no sign-in. p_list 'all' stops both. False when the key is unknown.
create or replace function fans.fn_public_email_unsubscribe(p_key uuid, p_list text, p_ip inet, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare v_pref fans.email_pref;
begin
    select * into v_pref from fans.email_pref p where p.email_key = p_key for update;
    if not found then return false; end if;
    insert into fans.email_consent (member_id, list, agreed, source, ip, created_at)
    select v_pref.member_id, l.list, false, 'unsubscribe-link', p_ip, p_now
    from (values ('alerts', v_pref.alerts), ('weekly', v_pref.weekly)) l (list, is_on)
    where l.is_on and p_list in (l.list, 'all');
    update fans.email_pref p set alerts = p.alerts and p_list not in ('alerts', 'all'),
                                 weekly = p.weekly and p_list not in ('weekly', 'all')
    where p.member_id = v_pref.member_id;
    return true;
end $$;

-- For the fan's data download.
create or replace function fans.fn_public_email_pref_export(p_member_id uuid)
returns text language sql stable security definer set search_path = '' as $$
    select jsonb_build_object(
        'cultures_followed', (select coalesce(jsonb_agg(jsonb_build_object('culture', c.site_name, 'since', c.followed_at)), '[]')
                              from fans.fn_public_follow_culture_mine(p_member_id) c),
        'alerts', coalesce((select p.alerts from fans.email_pref p where p.member_id = p_member_id), false),
        'weekly_email', coalesce((select p.weekly from fans.email_pref p where p.member_id = p_member_id), false),
        'choices', (select coalesce(jsonb_agg(jsonb_build_object('email', c.list, 'agreed', c.agreed, 'wording', c.wording,
                                                                'where', c.source, 'ip', host(c.ip), 'at', c.created_at) order by c.consent_id), '[]')
                    from fans.email_consent c where c.member_id = p_member_id))::text
$$;

-- ---- Sending -----------------------------------------------------------------------------------------------

-- Takes the next fan whose email is due and marks them done, so two copies of the site never write to the same fan.
-- Returns no row when nobody is due, when emails are switched off, or when the day's limit is reached.
-- alerts: once a day from 9 am where the fan lives; weekly: from Friday 9 am, or during the weekend when Friday was full.
-- A fan who gave no time zone is taken to be in Eastern time. since: where to start looking for what is new.
create or replace function fans.fn_public_email_claim(p_list text, p_now timestamptz)
returns table (member_id uuid, email text, lang text, email_key uuid, since timestamptz, checked_before timestamptz)
language plpgsql security definer set search_path = '' as $$
declare v_set fans.email_setting; v_due record;
begin
    select * into v_set from fans.email_setting;
    if not coalesce(v_set.enabled, false) or p_list not in ('alerts', 'weekly')
       or (select count(*) from fans.email_sent s where s.sent_at >= date_trunc('day', p_now at time zone 'utc') at time zone 'utc') >= v_set.daily_cap then
        return;
    end if;
    select p.member_id as id, m.email::text as address, m.lang::text as speaks, p.email_key as key,
           case p_list when 'alerts' then p.alerts_checked_at else p.weekly_checked_at end as before
    into v_due
    from fans.email_pref p
    join fans.member m on m.member_id = p.member_id and m.status = 'active'
    cross join lateral (select coalesce(m.time_zone, 'America/New_York') as tz) z
    cross join lateral (select p_now at time zone z.tz as at) here
    where extract(hour from here.at) between 9 and 20
      and case p_list
          when 'alerts' then p.alerts and (p.alerts_checked_at is null or (p.alerts_checked_at at time zone z.tz)::date < here.at::date)
          else p.weekly and extract(isodow from here.at) >= 5
               and (p.weekly_checked_at is null or p.weekly_checked_at < p_now - interval '4 days') end
    order by 5 nulls first, p.member_id
    limit 1
    for update of p skip locked;
    if not found then return; end if;
    if p_list = 'alerts' then
        update fans.email_pref p set alerts_checked_at = p_now where p.member_id = v_due.id;
    else
        update fans.email_pref p set weekly_checked_at = p_now where p.member_id = v_due.id;
    end if;
    -- After a pause (emails switched off, site down) only the last days count, not the whole backlog.
    return query select v_due.id, v_due.address, v_due.speaks, v_due.key,
        case p_list when 'alerts' then greatest(coalesce(v_due.before, p_now - interval '1 day'), p_now - interval '3 days')
                    else p_now - interval '7 days' end, v_due.before;
end $$;

-- Puts a fan back when their email was refused, for the next round.
create or replace function fans.fn_public_email_release(p_list text, p_member_id uuid, p_checked_before timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.email_pref p set
        alerts_checked_at = case p_list when 'alerts' then p_checked_before else p.alerts_checked_at end,
        weekly_checked_at = case p_list when 'weekly' then p_checked_before else p.weekly_checked_at end
    where p.member_id = p_member_id
$$;

-- Counts an email that was sent. Counts older than 90 days are dropped.
create or replace function fans.fn_public_email_sent_add(p_list text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    delete from fans.email_sent s where s.sent_at < p_now - interval '90 days';
    insert into fans.email_sent (list, sent_at) values (p_list, p_now);
$$;

-- ---- The admin page -----------------------------------------------------------------------------------------

create or replace function fans.fn_public_email_setting_get(p_now timestamptz)
returns table (enabled boolean, mailing_address text, daily_cap integer, last_run_at timestamptz, last_error text,
               last_error_at timestamptz, alerts_fans integer, weekly_fans integer, sent_today integer, sent_week integer)
language sql stable security definer set search_path = '' as $$
    select s.enabled, s.mailing_address, s.daily_cap, s.last_run_at, s.last_error, s.last_error_at,
           (select count(*) from fans.email_pref p join fans.member m using (member_id) where p.alerts and m.status = 'active')::integer,
           (select count(*) from fans.email_pref p join fans.member m using (member_id) where p.weekly and m.status = 'active')::integer,
           (select count(*) from fans.email_sent x where x.sent_at >= date_trunc('day', p_now at time zone 'utc') at time zone 'utc')::integer,
           (select count(*) from fans.email_sent x where x.sent_at > p_now - interval '7 days')::integer
    from fans.email_setting s
$$;

-- Owners only. 'ok', 'not_allowed', or 'invalid' (switched on without a mailing address).
create or replace function fans.fn_public_email_setting_save(p_actor_id uuid, p_enabled boolean, p_mailing_address text,
    p_daily_cap integer, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v_address text := nullif(btrim(p_mailing_address), '');
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    if p_daily_cap is null or p_daily_cap not between 0 and 100000 or length(coalesce(v_address, '')) > 300
       or (p_enabled and length(coalesce(v_address, '')) < 10) then
        return 'invalid';
    end if;
    update fans.email_setting set enabled = p_enabled, mailing_address = v_address, daily_cap = p_daily_cap,
        updated_at = p_now, updated_by = p_actor_id;
    return 'ok';
end $$;

-- The last problem while sending; null clears it.
create or replace function fans.fn_public_email_error_note(p_error text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.email_setting set last_error = left(p_error, 300), last_error_at = case when p_error is not null then p_now end
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig, p.proname as name
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('alert_public_items', 'fn_public_follow_culture_state',
            'fn_public_follow_culture_set', 'fn_public_follow_culture_mine', 'fn_public_alert_scan', 'fn_public_alert_list',
            'fn_public_email_pref_get', 'fn_public_email_pref_set', 'fn_public_email_pref_by_key', 'fn_public_email_unsubscribe',
            'fn_public_email_pref_export', 'fn_public_email_claim', 'fn_public_email_release', 'fn_public_email_sent_add',
            'fn_public_email_setting_get', 'fn_public_email_setting_save', 'fn_public_email_error_note')
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if f.name <> 'alert_public_items' and exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
end $$;

commit;
