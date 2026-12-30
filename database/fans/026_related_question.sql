-- Kreyol Music community: "Something to read next" under each thread (more threads, a song and an article), and
-- "Question of the week", one thread that an admin pins to the top of the Community page.
-- Requires 022_thread_topics.sql. Additive only: one new table, one new column on fans.topic, new functions, so the
-- site's previous version keeps working after this runs: run it BEFORE deploying the new version. Safe to run twice.
-- Rollback: database/fans/026_related_question.down.sql

begin;

-- ---- Question of the week --------------------------------------------------------------------------

-- Every question that was pinned, and when. The one without an end is on the page now.
create table if not exists fans.weekly_question (
    question_id bigint generated always as identity primary key,
    thread_id   bigint not null references fans.thread (thread_id) on delete cascade,
    pinned_at   timestamptz not null default now(),
    ended_at    timestamptz
);
create unique index if not exists weekly_question_current on fans.weekly_question ((true)) where ended_at is null;
create index if not exists weekly_question_thread on fans.weekly_question (thread_id);
alter table fans.weekly_question enable row level security;
revoke all on fans.weekly_question from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.weekly_question from anon, authenticated;
    end if;
end $$;

-- The pinned thread, or null when there is none or it has been taken down.
create or replace function fans.fn_public_social_question_current()
returns bigint language sql stable security definer set search_path = '' as $$
    select q.thread_id from fans.weekly_question q
    join fans.thread t on t.thread_id = q.thread_id and t.status = 'active'
    where q.ended_at is null
$$;

-- Pins a live thread in place of the current one, or only unpins it (p_thread_id null).
-- Returns ok, not_allowed, not_found or invalid (the thread isn't live).
create or replace function fans.fn_public_admin_question_set(p_actor_id uuid, p_thread_id bigint, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v_status text;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return 'not_allowed'; end if;
    -- Two admins pinning at the same moment wait for each other.
    lock table fans.weekly_question in share row exclusive mode;
    if p_thread_id is not null then
        select t.status into v_status from fans.thread t where t.thread_id = p_thread_id;
        if not found then return 'not_found'; end if;
        if v_status <> 'active' then return 'invalid'; end if;
        if exists (select from fans.weekly_question q where q.ended_at is null and q.thread_id = p_thread_id) then
            return 'ok';
        end if;
    end if;
    update fans.weekly_question q set ended_at = p_now where q.ended_at is null;
    if p_thread_id is not null then
        insert into fans.weekly_question (thread_id, pinned_at) values (p_thread_id, p_now);
    end if;
    return 'ok';
end $$;

-- ---- Something to read next ------------------------------------------------------------------------

-- The article subcategories that fit a topic. Null: articles from any of them.
alter table fans.topic add column if not exists news_subcategories integer[];
update fans.topic t set news_subcategories = m.ids
from (values ('music', array[4, 31]), ('artists', array[4, 31]), ('language-history', array[2, 3]),
             ('food', (select array_agg(s.articlesubcategory_id::integer order by s.articlesubcategory_id)
                       from public.tarticlesubcategory s where s.articlecategory_id = 6))) as m (topic_key, ids)
where t.topic_key = m.topic_key and t.news_subcategories is null;

-- Lower case, no accents, one space between words and at both ends, so ' name ' finds whole words only.
create or replace function fans.fn_public_social_plain_words(p_text text)
returns text language sql immutable set search_path = '' as $$
    select ' ' || btrim(regexp_replace(translate(lower(coalesce(p_text, '')),
        'àáâãäåçèéêëìíîïñòóôõöùúûüýÿ', 'aaaaaaceeeeiiiinooooouuuuyy'), '[^a-z0-9]+', ' ', 'g')) || ' '
$$;

-- The public artists a thread names. One-word names are often ordinary words too (Lakol is "school"), so those
-- count only under the music and artists topics.
create or replace function fans.fn_public_social_thread_artists(p_thread_id bigint)
returns table (artist_id integer, name text)
language sql stable security definer set search_path = '' as $$
    select a.artist_id::integer, n.name
    from fans.thread t
    cross join lateral (select fans.fn_public_social_plain_words(t.title || ' ' || t.body) as words) w
    cross join public.tartist a
    cross join lateral (select fans.fn_public_social_plain_words(a.artist_name) as name) n
    where t.thread_id = p_thread_id
      and (btrim(n.name) like '% %' or (length(btrim(n.name)) >= 4 and t.topic_key in ('music', 'artists')))
      and strpos(w.words, n.name) > 0
      and public.fn_public_artist_is_public(a.artist_id)
$$;

-- Other live threads: the same topic first, then the same culture, then the latest activity.
create or replace function fans.fn_public_social_thread_related_list(p_thread_id bigint, p_limit integer)
returns table (thread_id bigint, member_id uuid, author_name text, site_id integer, lang text, title text, body text,
               status text, created_at timestamptz, reply_count integer, last_activity_at timestamptz, topic_key text)
language sql stable security definer set search_path = '' as $$
    select t.thread_id, t.member_id, coalesce(m.display_name, 'Fan'), t.site_id, t.lang, t.title, t.body, t.status,
           t.created_at, coalesce(c.n, 0)::integer, greatest(t.created_at, coalesce(c.last_at, t.created_at)), t.topic_key
    from fans.thread here
    join fans.thread t on t.thread_id <> here.thread_id and t.status = 'active'
    join fans.member m on m.member_id = t.member_id
    left join lateral (
        select count(*) as n, max(x.created_at) as last_at
        from fans.comment x
        where x.target_type = 'thread' and x.target_id = t.thread_id and x.status = 'active') c on true
    where here.thread_id = p_thread_id
    order by coalesce(t.topic_key = here.topic_key, false) desc, coalesce(t.site_id = here.site_id, false) desc,
             11 desc, t.thread_id desc
    limit greatest(p_limit, 0)
$$;

-- Songs with a link for a thread: by an artist it names (the song it names first), else from the thread's culture,
-- else any. Which one of the many is picked differs per thread but stays the same on every visit.
-- Columns as in public.fn_public_track_search.
create or replace function fans.fn_public_social_thread_song_list(p_thread_id bigint, p_limit integer)
returns table (track_id integer, track_title text, track_number integer, duration_seconds integer, platform_url text,
               artists text, release_id bigint, release_title text, cover_url text, release_date date, label_id integer)
language sql stable security definer set search_path = '' as $$
    with named as materialized (
        select n.artist_id from fans.fn_public_social_thread_artists(p_thread_id) n
    ), tracks as (
        select t.track_id, btrim(t.track_title) as title, t.track_duration_seconds, t.track_external_platform_url1 as url,
               t.release_id, row_number() over (partition by t.release_id order by t.track_id)::integer as track_number
        from public.ttrack t
        where t.track_status = 'ac' and btrim(coalesce(t.track_title, '')) <> ''
    ), picked as (
        select tr.*, rel.release_title, rel.release_cover_url, rel.release_date, rel.label_id,
               row_number() over (order by
                   by_named.yes desc,
                   (by_named.yes and strpos(w.words, fans.fn_public_social_plain_words(tr.title)) > 0) desc,
                   -- The artist's culture: every release is filed under Haiti.
                   exists (select from public.ttrackartist ta join public.tartist a on a.artist_id = ta.artist_id
                           where ta.track_id = tr.track_id and a.site_id = th.site_id) desc,
                   (btrim(coalesce(rel.release_cover_url, '')) <> '') desc,
                   md5(p_thread_id || ':' || tr.track_id)) as place
        from fans.thread th
        cross join lateral (select fans.fn_public_social_plain_words(th.title || ' ' || th.body) as words) w
        cross join tracks tr
        join public.trelease rel on rel.release_id = tr.release_id and rel.release_status = 'ac'
        join public.tlabel lb on lb.label_id = rel.label_id and lb.label_status = 'ac'
        cross join lateral (select exists (select from public.ttrackartist ta join named n on n.artist_id = ta.artist_id
                                           where ta.track_id = tr.track_id) as yes) by_named
        where th.thread_id = p_thread_id and tr.url ~* '^https?://([a-z]+\.)?(youtube\.com|youtu\.be)/'
    )
    select p.track_id::integer, p.title::text, p.track_number, p.track_duration_seconds::integer, p.url::text,
           (select string_agg(distinct btrim(a.artist_name), ', ')
            from public.ttrackartist ta join public.tartist a on a.artist_id = ta.artist_id
            where ta.track_id = p.track_id and public.fn_public_artist_is_public(a.artist_id))::text,
           p.release_id::bigint, btrim(p.release_title)::text, p.release_cover_url::text, p.release_date, p.label_id::integer
    from picked p
    where p.place <= p_limit
    order by p.place
$$;

-- Published articles for a thread: about an artist it names, then the ones that fit its topic; among those, the ones
-- whose title shares the most telling words with the thread's title, then its culture, then a translation in p_lang,
-- then the newest. Titles are compared in English and in the thread's own language. Columns as in
-- public.fn_public_news_page, without the total.
create or replace function fans.fn_public_social_thread_article_list(p_thread_id bigint, p_lang text, p_limit integer)
returns table (news_id bigint, site_id smallint, news_media text, news_media_content text, published_at timestamptz,
               lang text, title text, summary text, english_title text)
language sql stable security definer set search_path = '' as $$
    with here as materialized (
        select t.title, t.lang, t.site_id, tp.news_subcategories
        from fans.thread t left join fans.topic tp on tp.topic_key = t.topic_key
        where t.thread_id = p_thread_id
    ), named as materialized (
        select n.name from fans.fn_public_social_thread_artists(p_thread_id) n
    ), configs (lang, config) as (
        values ('en', 'pg_catalog.english'::regconfig), ('fr', 'pg_catalog.french'), ('es', 'pg_catalog.spanish'),
               ('pt', 'pg_catalog.portuguese'), ('ht', 'pg_catalog.simple')
    ), titles as materialized (
        select n.news_id, l.nl_lang, l.nl_title, to_tsvector(c.config, l.nl_title) as words
        from here h
        join configs c on c.lang in ('en', h.lang)
        join public.tnews_localized l on l.nl_lang = c.lang
        join public.tnews n on n.news_id = l.news_id and n.news_status = 'published' and n.review_status = 'published'
    ), asked as (
        select c.lang, w.lexeme
        from here h
        join configs c on c.lang in ('en', h.lang)
        cross join lateral unnest(to_tsvector(c.config, h.title)) w
        where length(w.lexeme) >= 4
    ), shared as (
        select t.news_id, a.lexeme, t.nl_lang, count(*) over (partition by t.nl_lang, a.lexeme) as found
        from titles t join asked a on a.lang = t.nl_lang and t.words @@ quote_literal(a.lexeme)::tsquery
    ), word_score as (
        -- A word that few titles have tells more than one that many have.
        select s.news_id, max(s.score) as score
        from (select x.news_id, x.nl_lang, sum(1 / ln(x.found + 1.72)) as score from shared x group by 1, 2) s
        group by s.news_id
    )
    select n.news_id::bigint, n.site_id::smallint, n.news_media::text, n.news_media_content::text, n.published_at,
           coalesce(l.nl_lang, o.nl_lang)::text, coalesce(l.nl_title, o.nl_title)::text,
           coalesce(l.nl_short_description, o.nl_short_description)::text, en.nl_title::text
    from here h
    cross join public.tnews n
    left join public.tnews_localized l on l.news_id = n.news_id and l.nl_lang = p_lang
    left join lateral (
        select x.nl_lang, x.nl_title, x.nl_short_description
        from public.tnews_localized x
        where x.news_id = n.news_id
        order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id
        limit 1) o on true
    left join public.tnews_localized en on en.news_id = n.news_id and en.nl_lang = 'en'
    left join word_score ws on ws.news_id = n.news_id
    where n.news_status = 'published' and n.review_status = 'published' and coalesce(l.nl_title, o.nl_title) is not null
    order by exists (select from named a join titles t on t.news_id = n.news_id
                     where strpos(fans.fn_public_social_plain_words(t.nl_title), a.name) > 0) desc,
             coalesce(n.article_subcategory_id::integer = any (h.news_subcategories), false) desc,
             coalesce(ws.score, 0) desc,
             coalesce(n.site_id = h.site_id, false) desc,
             (l.nl_lang is not null) desc,
             n.published_at desc nulls last, n.news_id desc
    limit greatest(p_limit, 0)
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_social_question_current', 'fn_public_admin_question_set',
            'fn_public_social_plain_words', 'fn_public_social_thread_artists', 'fn_public_social_thread_related_list',
            'fn_public_social_thread_song_list', 'fn_public_social_thread_article_list')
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
