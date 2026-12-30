-- Kreyol Music automatic translation: every 2 minutes the website asks for the next text that has no translation,
-- sends it to the AI service and saves the answer, until the month's spending limit is reached.
-- Articles, events and artist biographies are saved in their usual public.*_localized tables, so kreyolmusic.com
-- shows them too; contributor bios and community threads have no such table and are kept in fans.translation.
-- An existing translation is never changed: only missing ones are added.
-- Requires 012_admin.sql and 022_thread_topics.sql. Additive only: three new tables, new functions and a trigger on
-- fans.thread, so the site's previous version keeps working after this runs: run it BEFORE deploying the new version.
-- Automatic translation starts switched off; an owner switches it on at /admin/translations. Safe to run twice.
-- Rollback: database/fans/027_translation.down.sql

begin;

-- One row per text and language that was, or is being, translated automatically.
create table if not exists fans.translation (
    kind        text not null check (kind in ('news', 'event', 'artist', 'contributor', 'thread')),
    item_id     text not null,
    lang        text not null check (lang in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')),
    status      text not null check (status in ('working', 'done', 'failed')),
    source_hash text not null,           -- of the text that was translated
    result_hash text,                    -- of what was saved in a *_localized table; null when the text was already in this language
    fields      jsonb,                   -- the translation, for contributors and threads
    attempts    integer not null default 1,
    error       text,
    claimed_at  timestamptz not null,
    updated_at  timestamptz not null,
    primary key (kind, item_id, lang)
);

-- What each request cost. The most it can cost is set aside before it is sent (reserved_usd); actual_usd replaces
-- that once the service has answered. A request with no answer keeps counting in full.
create table if not exists fans.translation_spend (
    spend_id      bigint generated always as identity primary key,
    kind          text not null,
    item_id       text not null,
    lang          text not null,
    model         text not null,
    reserved_usd  numeric(12, 6) not null check (reserved_usd >= 0),
    actual_usd    numeric(12, 6) check (actual_usd >= 0),
    input_tokens  integer,
    output_tokens integer,
    created_at    timestamptz not null
);
create index if not exists translation_spend_created on fans.translation_spend (created_at);

create table if not exists fans.translation_setting (
    only_row        boolean primary key default true check (only_row),
    enabled         boolean not null default false,
    monthly_cap_usd numeric(8, 2) not null default 10 check (monthly_cap_usd between 0 and 1000),
    kinds           text[] not null default array['news', 'event', 'artist', 'contributor', 'thread'],
    last_run_at     timestamptz,
    last_error      text,
    last_error_at   timestamptz,
    updated_at      timestamptz,
    updated_by      uuid
);
insert into fans.translation_setting (only_row) values (true) on conflict do nothing;

alter table fans.translation         enable row level security;
alter table fans.translation_spend   enable row level security;
alter table fans.translation_setting enable row level security;
revoke all on fans.translation, fans.translation_spend, fans.translation_setting from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.translation, fans.translation_spend, fans.translation_setting from anon, authenticated;
    end if;
end $$;

-- A deleted thread (or a deleted fan's threads) takes its translations with it.
create or replace function fans.fn_public_translation_thread_deleted()
returns trigger language plpgsql security definer set search_path = '' as $$
begin
    delete from fans.translation t where t.kind = 'thread' and t.item_id = old.thread_id::text;
    return old;
end $$;
drop trigger if exists thread_translation_delete on fans.thread;
create trigger thread_translation_delete after delete on fans.thread
    for each row execute function fans.fn_public_translation_thread_deleted();

-- ---- What there is to translate --------------------------------------------------------------------

-- The original text of everything the public can read. p_item_id null: every item of those kinds.
create or replace function fans.fn_public_translation_source_list(p_kinds text[], p_item_id text)
returns table (kind text, item_id text, place integer, dated timestamptz, lang text, fields jsonb, source_hash text)
language sql stable security definer set search_path = '' as $$
    select s.kind, s.item_id, s.place, s.dated, s.lang, s.fields, md5(s.fields::text)
    from (
        select 'news' as kind, n.news_id::text as item_id, 2 as place, coalesce(n.published_at, n.created_at) as dated,
               o.nl_lang::text as lang,
               jsonb_strip_nulls(jsonb_build_object('title', nullif(btrim(o.nl_title), ''),
                   'summary', nullif(btrim(o.nl_short_description), ''), 'body', nullif(btrim(o.nl_description), ''))) as fields
        from public.tnews n
        cross join lateral (select x.* from public.tnews_localized x where x.news_id = n.news_id
            order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id limit 1) o
        where 'news' = any (p_kinds) and (p_item_id is null or n.news_id::text = p_item_id)
          and n.news_status = 'published' and n.review_status = 'published'
        union all
        select 'event', e.event_id::text, 1, e.created_at, o.el_lang::text,
               jsonb_strip_nulls(jsonb_build_object('title', nullif(btrim(o.el_title), ''),
                   'summary', nullif(btrim(o.el_short_description), ''), 'body', nullif(btrim(o.el_description), ''),
                   'action', nullif(btrim(o.el_action_text), '')))
        from public.tevent e
        cross join lateral (select x.* from public.tevent_localized x
            where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null
            order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1) o
        where 'event' = any (p_kinds) and (p_item_id is null or e.event_id::text = p_item_id)
          and e.review_status = 'published' and lower(e.event_status) in ('ac', 'published')
          and e.event_date_start is not null
        union all
        select 'artist', a.artist_id::text, 1, a.artist_created_at, o.al_lang::text,
               jsonb_build_object('body', btrim(o.al_description))
        from public.tartist a
        cross join lateral (select x.* from public.tartist_localized x
            where x.artist_id = a.artist_id and nullif(btrim(x.al_description), '') is not null
            order by coalesce(x.is_original_version, false) desc, (x.al_lang = 'en') desc, x.al_id limit 1) o
        where 'artist' = any (p_kinds) and (p_item_id is null or a.artist_id::text = p_item_id)
          and public.fn_public_artist_is_public(a.artist_id)
        union all
        select 'contributor', p.id::text, 1, p.created_at, coalesce(p.language, 'en')::text,
               jsonb_build_object('body', btrim(p.bio))
        from public.tprofile p
        where 'contributor' = any (p_kinds) and (p_item_id is null or p.id::text = p_item_id)
          and p.role in ('contributor', 'admin') and nullif(btrim(p.display_name), '') is not null
          and nullif(btrim(p.bio), '') is not null
        union all
        select 'thread', t.thread_id::text, 0, t.created_at, t.lang::text,
               jsonb_build_object('title', btrim(t.title), 'body', btrim(t.body))
        from fans.thread t
        where 'thread' = any (p_kinds) and (p_item_id is null or t.thread_id::text = p_item_id) and t.status = 'active'
    ) s
$$;

-- Each original with each language it has no text in. The language of a thread or a bio is only a guess (it is the
-- language of the page it was written on), so those are also checked in their own language.
create or replace function fans.fn_public_translation_missing_list(p_kinds text[])
returns table (kind text, item_id text, place integer, dated timestamptz, source_lang text, lang text, fields jsonb, source_hash text)
language sql stable security definer set search_path = '' as $$
    select s.kind, s.item_id, s.place, s.dated, s.lang, l.lang, s.fields, s.source_hash
    from fans.fn_public_translation_source_list(p_kinds, null) s
    cross join unnest(array['en', 'fr', 'ht', 'es', 'pt', 'zh', 'ja']) l (lang)
    where case s.kind
        when 'news' then not exists (select from public.tnews_localized x where x.news_id = s.item_id::bigint and x.nl_lang = l.lang)
        when 'event' then not exists (select from public.tevent_localized x where x.event_id = s.item_id::bigint and x.el_lang = l.lang)
        when 'artist' then not exists (select from public.tartist_localized x where x.artist_id = s.item_id::integer and x.al_lang = l.lang)
        else not exists (select from fans.translation t where t.kind = s.kind and t.item_id = s.item_id and t.lang = l.lang
                         and t.status = 'done' and t.source_hash = s.source_hash) end
$$;

-- What a *_localized row says now, to tell whether someone has edited an automatic translation since.
create or replace function fans.fn_public_translation_row_hash(p_kind text, p_item_id text, p_lang text)
returns text language sql stable security definer set search_path = '' as $$
    select case p_kind
        when 'news' then (select md5(jsonb_build_array(x.nl_title, x.nl_short_description, x.nl_description)::text)
                          from public.tnews_localized x where x.news_id = p_item_id::bigint and x.nl_lang = p_lang)
        when 'event' then (select md5(jsonb_build_array(x.el_title, x.el_short_description, x.el_description, x.el_action_text)::text)
                           from public.tevent_localized x where x.event_id = p_item_id::bigint and x.el_lang = p_lang
                           order by x.el_id limit 1)
        when 'artist' then (select md5(jsonb_build_array(x.al_description)::text)
                            from public.tartist_localized x where x.artist_id = p_item_id::integer and x.al_lang = p_lang
                            order by x.al_id limit 1) end
$$;

-- ---- The job ---------------------------------------------------------------------------------------

-- Takes the next text to translate, or returns no row: switched off, or nothing left. Threads come first, then events
-- and biographies, then articles from the newest. A text is given up after 3 failed attempts, until it changes.
create or replace function fans.fn_public_translation_claim(p_now timestamptz)
returns table (kind text, item_id text, lang text, source_lang text, fields jsonb, source_hash text)
language plpgsql security definer set search_path = '' as $$
declare v_set fans.translation_setting; v_next record;
begin
    perform pg_advisory_xact_lock(hashtext('fans.translation'));
    select * into v_set from fans.translation_setting;
    if not v_set.enabled then return; end if;
    select m.* into v_next
    from fans.fn_public_translation_missing_list(v_set.kinds) m
    left join fans.translation t on t.kind = m.kind and t.item_id = m.item_id and t.lang = m.lang
    where t.kind is null or t.status = 'done'
       or (t.status = 'working' and t.claimed_at < p_now - interval '15 minutes' and (t.attempts < 3 or t.source_hash <> m.source_hash))
       or (t.status = 'failed' and (t.source_hash <> m.source_hash
                                    or (t.attempts < 3 and t.claimed_at < p_now - interval '10 minutes')))
    order by m.place, m.dated desc nulls last, m.item_id, array_position(array['en', 'fr', 'ht', 'es', 'pt', 'zh', 'ja'], m.lang)
    limit 1;
    if not found then return; end if;
    insert into fans.translation as t (kind, item_id, lang, status, source_hash, attempts, claimed_at, updated_at)
    values (v_next.kind, v_next.item_id, v_next.lang, 'working', v_next.source_hash, 1, p_now, p_now)
    on conflict on constraint translation_pkey do update set
        status = 'working', claimed_at = p_now, updated_at = p_now, error = null, fields = null, result_hash = null,
        attempts = case when t.status <> 'done' and t.source_hash = excluded.source_hash then t.attempts + 1 else 1 end,
        source_hash = excluded.source_hash;
    return query select v_next.kind, v_next.item_id, v_next.lang, v_next.source_lang, v_next.fields, v_next.source_hash;
end $$;

-- The first moment of p_now's month, in UTC: spending is counted from here.
create or replace function fans.fn_public_translation_month_start(p_now timestamptz)
returns timestamptz language sql immutable set search_path = '' as $$
    select date_trunc('month', p_now at time zone 'utc') at time zone 'utc'
$$;

-- Sets aside the most a request can cost. Null, and nothing may be sent, when that could pass the month's limit.
create or replace function fans.fn_public_translation_spend_reserve(p_kind text, p_item_id text, p_lang text,
    p_model text, p_max_usd numeric, p_now timestamptz)
returns bigint language plpgsql security definer set search_path = '' as $$
declare v_id bigint; v_set fans.translation_setting; v_spent numeric;
begin
    -- One at a time, so two requests can't both take the last of the money.
    perform pg_advisory_xact_lock(hashtext('fans.translation'));
    select * into v_set from fans.translation_setting;
    select coalesce(sum(coalesce(s.actual_usd, s.reserved_usd)), 0) into v_spent
    from fans.translation_spend s where s.created_at >= fans.fn_public_translation_month_start(p_now);
    if not v_set.enabled or p_max_usd is null or p_max_usd < 0 or v_spent + p_max_usd > v_set.monthly_cap_usd then return null; end if;
    insert into fans.translation_spend (kind, item_id, lang, model, reserved_usd, created_at)
    values (p_kind, p_item_id, p_lang, p_model, p_max_usd, p_now) returning spend_id into v_id;
    return v_id;
end $$;

create or replace function fans.fn_public_translation_spend_settle(p_spend_id bigint, p_usd numeric,
    p_input_tokens integer, p_output_tokens integer)
returns void language sql security definer set search_path = '' as $$
    update fans.translation_spend set actual_usd = p_usd, input_tokens = p_input_tokens, output_tokens = p_output_tokens
    where spend_id = p_spend_id
$$;

-- Puts a text back without counting an attempt: the problem was not the text.
create or replace function fans.fn_public_translation_release(p_kind text, p_item_id text, p_lang text)
returns void language sql security definer set search_path = '' as $$
    delete from fans.translation t
    where t.kind = p_kind and t.item_id = p_item_id and t.lang = p_lang and t.status = 'working' and t.attempts <= 1;
    update fans.translation t set status = 'failed', attempts = t.attempts - 1
    where t.kind = p_kind and t.item_id = p_item_id and t.lang = p_lang and t.status = 'working';
$$;

create or replace function fans.fn_public_translation_fail(p_kind text, p_item_id text, p_lang text, p_error text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.translation t set status = 'failed', error = left(p_error, 300), updated_at = p_now
    where t.kind = p_kind and t.item_id = p_item_id and t.lang = p_lang and t.status = 'working'
$$;

-- Saves a finished translation. p_fields null: the text was in this language already.
-- Returns 'ok', or 'changed' when the original was edited or taken down meanwhile (nothing is saved).
create or replace function fans.fn_public_translation_save(p_kind text, p_item_id text, p_lang text, p_source_hash text,
    p_fields jsonb, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v_fields jsonb; v_added integer := 0;
begin
    perform pg_advisory_xact_lock(hashtext('fans.translation'));
    select coalesce(p_fields, s.fields) into v_fields
    from fans.fn_public_translation_source_list(array[p_kind], p_item_id) s where s.source_hash = p_source_hash;
    if not found then
        delete from fans.translation t where t.kind = p_kind and t.item_id = p_item_id and t.lang = p_lang;
        return 'changed';
    end if;
    if p_kind = 'news' then
        insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_short_description, nl_description, is_original_text, created_at)
        values (p_item_id::bigint, p_lang, v_fields ->> 'title', v_fields ->> 'summary', v_fields ->> 'body', false, p_now)
        on conflict (news_id, nl_lang) do nothing;
        get diagnostics v_added = row_count;
    elsif p_kind = 'event' then
        insert into public.tevent_localized (site_id, event_id, el_lang, el_title, el_short_description, el_description,
                                             el_action_text, is_original_version, created_at)
        select e.site_id, e.event_id, p_lang, v_fields ->> 'title', v_fields ->> 'summary', v_fields ->> 'body',
               v_fields ->> 'action', false, p_now
        from public.tevent e where e.event_id = p_item_id::bigint
          and not exists (select from public.tevent_localized x where x.event_id = e.event_id and x.el_lang = p_lang);
        get diagnostics v_added = row_count;
    elsif p_kind = 'artist' then
        insert into public.tartist_localized (artist_id, al_lang, al_description, is_original_version, created_at)
        select a.artist_id, p_lang, v_fields ->> 'body', false, p_now
        from public.tartist a where a.artist_id = p_item_id::integer
          and not exists (select from public.tartist_localized x where x.artist_id = a.artist_id and x.al_lang = p_lang);
        get diagnostics v_added = row_count;
    end if;
    update fans.translation t set status = 'done', error = null, updated_at = p_now,
        fields = case when p_kind in ('contributor', 'thread') then p_fields end,
        result_hash = case when v_added > 0 and p_fields is not null
                           then fans.fn_public_translation_row_hash(p_kind, p_item_id, p_lang) end
    where t.kind = p_kind and t.item_id = p_item_id and t.lang = p_lang;
    return 'ok';
end $$;

-- Notes that a run took place, and what stopped it, if anything. Also drops bios of profiles that are gone.
create or replace function fans.fn_public_translation_run_note(p_error text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.translation_setting set last_run_at = p_now, last_error = left(p_error, 300),
        last_error_at = case when p_error is not null then p_now end;
    delete from fans.translation t where t.kind = 'contributor'
        and not exists (select from public.tprofile p where p.id::text = t.item_id);
$$;

-- ---- Showing translations ----------------------------------------------------------------------------

-- True when this article's, event's or artist's text in p_lang is an automatic translation that nobody has edited.
create or replace function fans.fn_public_translation_is_auto(p_kind text, p_item_id text, p_lang text)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (select from fans.translation t
                   where t.kind = p_kind and t.item_id = p_item_id and t.lang = p_lang and t.status = 'done'
                     and t.result_hash = fans.fn_public_translation_row_hash(p_kind, p_item_id, p_lang))
$$;

-- Translations of threads or bios into p_lang, only while they match the original as it is now.
create or replace function fans.fn_public_translation_text_list(p_kind text, p_item_ids text[], p_lang text)
returns table (item_id text, title text, body text)
language sql stable security definer set search_path = '' as $$
    select t.item_id, t.fields ->> 'title', t.fields ->> 'body'
    from fans.translation t
    cross join lateral fans.fn_public_translation_source_list(array[p_kind], t.item_id) s
    where t.kind = p_kind and p_kind in ('contributor', 'thread') and t.item_id = any (p_item_ids) and t.lang = p_lang
      and t.status = 'done' and t.fields is not null and s.source_hash = t.source_hash
$$;

-- ---- Admin page (owners) -------------------------------------------------------------------------------

create or replace function fans.fn_public_admin_translation_item(p_now timestamptz)
returns table (enabled boolean, monthly_cap_usd numeric, kinds text[], last_run_at timestamptz, last_error text,
               month_usd numeric, month_requests integer)
language sql stable security definer set search_path = '' as $$
    select s.enabled, s.monthly_cap_usd, s.kinds, s.last_run_at, s.last_error, m.usd, m.n
    from fans.translation_setting s
    cross join (select coalesce(sum(coalesce(x.actual_usd, x.reserved_usd)), 0) as usd, count(*)::integer as n
                from fans.translation_spend x where x.created_at >= fans.fn_public_translation_month_start(p_now)) m
$$;

-- For each kind: automatic translations made, texts still to translate, and texts given up on.
create or replace function fans.fn_public_admin_translation_progress_list()
returns table (kind text, done integer, waiting integer, failed integer, last_error text)
language sql stable security definer set search_path = '' as $$
    with kinds (kind, place) as (values ('news', 1), ('event', 2), ('artist', 3), ('contributor', 4), ('thread', 5)),
    missing as materialized (
        select m.kind, (t.status is distinct from 'done' and t.attempts >= 3 and t.source_hash = m.source_hash) is true as gave_up, t.error
        from fans.fn_public_translation_missing_list(array['news', 'event', 'artist', 'contributor', 'thread']) m
        left join fans.translation t on t.kind = m.kind and t.item_id = m.item_id and t.lang = m.lang)
    select k.kind,
           (select count(*) from fans.translation t where t.kind = k.kind and t.status = 'done'
                and (t.result_hash is not null or t.fields is not null))::integer,
           (select count(*) from missing m where m.kind = k.kind and not m.gave_up)::integer,
           (select count(*) from missing m where m.kind = k.kind and m.gave_up)::integer,
           (select max(m.error) from missing m where m.kind = k.kind and m.gave_up)
    from kinds k order by k.place
$$;

create or replace function fans.fn_public_admin_is_owner(p_user_id uuid)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (select from fans.admin_access a join public.tprofile p on p.id = a.user_id
                   where a.user_id = p_user_id and a.is_owner and p.role = 'admin')
$$;

-- Returns ok, not_allowed or invalid.
create or replace function fans.fn_public_admin_translation_save(p_actor_id uuid, p_enabled boolean, p_monthly_cap_usd numeric,
    p_kinds text[], p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    if p_enabled is null or p_monthly_cap_usd is null or p_monthly_cap_usd < 0 or p_monthly_cap_usd > 1000 or p_kinds is null
       or not p_kinds <@ array['news', 'event', 'artist', 'contributor', 'thread'] then return 'invalid'; end if;
    update fans.translation_setting set enabled = p_enabled, monthly_cap_usd = p_monthly_cap_usd, kinds = p_kinds,
        updated_at = p_now, updated_by = p_actor_id;
    return 'ok';
end $$;

-- Gives the texts that failed three more attempts.
create or replace function fans.fn_public_admin_translation_retry(p_actor_id uuid)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    delete from fans.translation t where t.status = 'failed' or (t.status = 'working' and t.claimed_at < now() - interval '1 hour');
    return 'ok';
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_translation\_%'
            or p.proname like 'fn\_public\_admin\_translation\_%' or p.proname = 'fn_public_admin_is_owner')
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
