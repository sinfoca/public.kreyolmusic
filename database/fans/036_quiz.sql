-- Daily culture quiz: one question a day with four answers, the same for everyone, at /{lang}/quiz and on the home page.
-- The site asks the AI service for drafts, each written from one published article, historical event or artist biography
-- and carrying the sentence that proves the answer. Nothing is shown until an admin with the community section approves
-- it at /admin/quiz; it then gets its own day and is translated like the site's other texts.
-- Requires 012_admin.sql and 027_translation.sql. Additive only: three new tables and new functions; 'quiz' becomes one
-- more kind of text in fans.translation, and four functions of 027 are replaced to know it. The site's previous version
-- keeps working: run it BEFORE deploying the version that uses it. Safe to run twice. If 027 is ever run again, run this
-- one after it. Rollback: database/fans/036_quiz.down.sql

begin;

create table if not exists fans.quiz_question (
    quiz_id      bigint generated always as identity primary key,
    status       text not null default 'draft' check (status in ('draft', 'approved', 'rejected')),
    show_on      date unique,                 -- its day, in Montréal
    question     text not null check (length(btrim(question)) between 1 and 200),
    answers      text[] not null check (cardinality(answers) = 4 and array_position(answers, null) is null),
    correct      smallint not null check (correct between 1 and 4),
    explanation  text not null check (length(btrim(explanation)) between 1 and 500),
    source_kind  text check (source_kind in ('news', 'event', 'artist')),
    source_id    text,
    source_quote text,                        -- the sentence of the source that gives the answer
    created_at   timestamptz not null,
    created_by   uuid,                        -- null: drafted by the AI service
    updated_at   timestamptz not null,
    updated_by   uuid,
    check ((status = 'approved') = (show_on is not null)),
    check ((source_kind is null) = (source_id is null))
);

-- One answer per fan and question; the first one counts.
create table if not exists fans.quiz_answer (
    quiz_id      bigint not null references fans.quiz_question (quiz_id) on delete cascade,
    member_id    uuid not null references fans.member (member_id) on delete cascade,
    choice       smallint not null check (choice between 1 and 4),
    answered_at  timestamptz not null,
    primary key (quiz_id, member_id)
);
create index if not exists quiz_answer_member on fans.quiz_answer (member_id);

-- Texts already sent for a draft, so none is used twice.
create table if not exists fans.quiz_source (
    kind      text not null,
    item_id   text not null,
    outcome   text not null check (outcome in ('working', 'used', 'skipped', 'failed')),
    note      text,
    tried_at  timestamptz not null,
    primary key (kind, item_id)
);

alter table fans.quiz_question enable row level security;
alter table fans.quiz_answer   enable row level security;
alter table fans.quiz_source   enable row level security;
revoke all on fans.quiz_question, fans.quiz_answer, fans.quiz_source from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.quiz_question, fans.quiz_answer, fans.quiz_source from anon, authenticated;
    end if;
end $$;

-- ---- Translation: approved questions are one more kind of text ---------------------------------------

alter table fans.translation drop constraint if exists translation_kind_check;
alter table fans.translation add constraint translation_kind_check
    check (kind in ('news', 'event', 'artist', 'contributor', 'thread', 'quiz'));
-- Switched on the first time only (while the default doesn't have it yet): an owner may untick it later.
do $$ begin
    if (select c.column_default from information_schema.columns c where c.table_schema = 'fans'
        and c.table_name = 'translation_setting' and c.column_name = 'kinds') not like '%quiz%' then
        update fans.translation_setting set kinds = kinds || 'quiz'::text where not 'quiz' = any (kinds);
    end if;
end $$;
alter table fans.translation_setting alter column kinds set default array['news', 'event', 'artist', 'contributor', 'thread', 'quiz'];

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
        union all
        select 'quiz', q.quiz_id::text, -1, q.created_at, 'en',
               jsonb_build_object('question', q.question, 'answer1', q.answers[1], 'answer2', q.answers[2],
                   'answer3', q.answers[3], 'answer4', q.answers[4], 'explanation', q.explanation)
        from fans.quiz_question q
        where 'quiz' = any (p_kinds) and (p_item_id is null or q.quiz_id::text = p_item_id) and q.status = 'approved'
    ) s
$$;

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
        fields = case when p_kind in ('contributor', 'thread', 'quiz') then p_fields end,
        result_hash = case when v_added > 0 and p_fields is not null
                           then fans.fn_public_translation_row_hash(p_kind, p_item_id, p_lang) end
    where t.kind = p_kind and t.item_id = p_item_id and t.lang = p_lang;
    return 'ok';
end $$;

create or replace function fans.fn_public_admin_translation_progress_list()
returns table (kind text, done integer, waiting integer, failed integer, last_error text)
language sql stable security definer set search_path = '' as $$
    with kinds (kind, place) as (values ('news', 1), ('event', 2), ('artist', 3), ('contributor', 4), ('thread', 5), ('quiz', 6)),
    missing as materialized (
        select m.kind, (t.status is distinct from 'done' and t.attempts >= 3 and t.source_hash = m.source_hash) is true as gave_up, t.error
        from fans.fn_public_translation_missing_list(array['news', 'event', 'artist', 'contributor', 'thread', 'quiz']) m
        left join fans.translation t on t.kind = m.kind and t.item_id = m.item_id and t.lang = m.lang)
    select k.kind,
           (select count(*) from fans.translation t where t.kind = k.kind and t.status = 'done'
                and (t.result_hash is not null or t.fields is not null))::integer,
           (select count(*) from missing m where m.kind = k.kind and not m.gave_up)::integer,
           (select count(*) from missing m where m.kind = k.kind and m.gave_up)::integer,
           (select max(m.error) from missing m where m.kind = k.kind and m.gave_up)
    from kinds k order by k.place
$$;

create or replace function fans.fn_public_admin_translation_save(p_actor_id uuid, p_enabled boolean, p_monthly_cap_usd numeric,
    p_kinds text[], p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    if p_enabled is null or p_monthly_cap_usd is null or p_monthly_cap_usd < 0 or p_monthly_cap_usd > 1000 or p_kinds is null
       or not p_kinds <@ array['news', 'event', 'artist', 'contributor', 'thread', 'quiz'] then return 'invalid'; end if;
    update fans.translation_setting set enabled = p_enabled, monthly_cap_usd = p_monthly_cap_usd, kinds = p_kinds,
        updated_at = p_now, updated_by = p_actor_id;
    return 'ok';
end $$;

-- ---- The public page -----------------------------------------------------------------------------------

-- A source's title in p_lang, else its original one. Null when the public can't read it (any more).
create or replace function fans.fn_public_quiz_source_title(p_kind text, p_item_id text, p_lang text)
returns text language sql stable security definer set search_path = '' as $$
    select case p_kind
        when 'news' then coalesce((select x.nl_title from public.tnews_localized x
                                   where x.news_id = p_item_id::bigint and x.nl_lang = p_lang), s.fields ->> 'title')
        when 'event' then coalesce((select x.el_title from public.tevent_localized x
                                    where x.event_id = p_item_id::bigint and x.el_lang = p_lang order by x.el_id limit 1), s.fields ->> 'title')
        else (select a.artist_name::text from public.tartist a where a.artist_id = p_item_id::integer) end
    from fans.fn_public_translation_source_list(array[p_kind], p_item_id) s
$$;

-- The questions of these days, newest first, in p_lang when they are translated. shares: how many active fans picked each answer.
create or replace function fans.fn_public_quiz_list(p_from date, p_to date, p_lang text)
returns table (quiz_id bigint, show_on date, lang text, question text, answers text[], correct smallint, explanation text,
               source_kind text, source_id text, source_title text, shares integer[])
language sql stable security definer set search_path = '' as $$
    select q.quiz_id, q.show_on, case when t.f is null then 'en' else p_lang end,
           coalesce(t.f ->> 'question', q.question),
           case when t.f is null then q.answers else array[t.f ->> 'answer1', t.f ->> 'answer2', t.f ->> 'answer3', t.f ->> 'answer4'] end,
           q.correct, coalesce(t.f ->> 'explanation', q.explanation), q.source_kind, q.source_id,
           case when q.source_kind is not null then fans.fn_public_quiz_source_title(q.source_kind, q.source_id, p_lang) end,
           array(select (select count(*) from fans.quiz_answer a join fans.member m on m.member_id = a.member_id and m.status = 'active'
                         where a.quiz_id = q.quiz_id and a.choice = c)::integer from generate_series(1, 4) c order by c)
    from fans.quiz_question q
    left join lateral (
        select x.fields as f from fans.translation x
        join fans.fn_public_translation_source_list(array['quiz'], q.quiz_id::text) s on s.source_hash = x.source_hash
        where x.kind = 'quiz' and x.item_id = q.quiz_id::text and x.lang = p_lang and p_lang <> 'en'
          and x.status = 'done' and x.fields is not null) t on true
    where q.status = 'approved' and q.show_on between p_from and p_to
    order by q.show_on desc
$$;

-- What this fan picked today (null: nothing yet), how many questions in a row they answered, and their score.
-- A day without a question doesn't break the row, and neither does today before they answer.
create or replace function fans.fn_public_quiz_stats(p_member_id uuid, p_today date)
returns table (choice smallint, streak integer, answered integer, correct integer)
language sql stable security definer set search_path = '' as $$
    with mine as (
        select q.show_on, a.choice, a.choice = q.correct as is_right
        from fans.quiz_answer a join fans.quiz_question q on q.quiz_id = a.quiz_id
        where a.member_id = p_member_id and q.status = 'approved' and q.show_on <= p_today
    ), missed as (
        select max(q.show_on) as day from fans.quiz_question q
        where q.status = 'approved' and q.show_on < p_today and not exists (select from mine m where m.show_on = q.show_on)
    )
    select (select m.choice from mine m where m.show_on = p_today),
           (select count(*) from mine m, missed where missed.day is null or m.show_on > missed.day)::integer,
           (select count(*) from mine)::integer, (select count(*) from mine m where m.is_right)::integer
$$;

-- Returns ok, already (their first answer stays), closed (not today's question), not_allowed or invalid.
create or replace function fans.fn_public_quiz_answer(p_member_id uuid, p_quiz_id bigint, p_choice integer, p_today date, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if p_choice is null or p_choice not between 1 and 4 then return 'invalid'; end if;
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then return 'not_allowed'; end if;
    if not exists (select from fans.quiz_question q where q.quiz_id = p_quiz_id and q.status = 'approved' and q.show_on = p_today) then
        return 'closed';
    end if;
    insert into fans.quiz_answer (quiz_id, member_id, choice, answered_at) values (p_quiz_id, p_member_id, p_choice, p_now)
    on conflict do nothing;
    return case when found then 'ok' else 'already' end;
end $$;

-- For "download my data".
create or replace function fans.fn_public_quiz_export(p_member_id uuid)
returns jsonb language sql stable security definer set search_path = '' as $$
    select coalesce(jsonb_agg(jsonb_build_object('date', q.show_on, 'question', q.question, 'answer', q.answers[a.choice],
        'correct', a.choice = q.correct, 'answered_at', a.answered_at) order by a.answered_at), '[]')
    from fans.quiz_answer a join fans.quiz_question q on q.quiz_id = a.quiz_id where a.member_id = p_member_id
$$;

-- ---- Drafting ------------------------------------------------------------------------------------------

-- Takes a text to write the next draft from, or returns no row: automatic translation is off (drafting shares its switch
-- and its monthly limit), 10 drafts wait already, 30 days are filled, or 40 texts were tried in a day. Cultures with the
-- fewest questions come first. recent: the latest questions, so that they aren't asked again.
create or replace function fans.fn_public_quiz_draft_claim(p_today date, p_now timestamptz)
returns table (kind text, item_id text, title text, body text, recent text[])
language plpgsql security definer set search_path = '' as $$
declare v record;
begin
    perform pg_advisory_xact_lock(hashtext('fans.quiz'));
    if not coalesce((select s.enabled from fans.translation_setting s), false)
       or (select count(*) from fans.quiz_question q where q.status = 'draft') >= 10
       or (select count(*) from fans.quiz_question q where q.status = 'approved' and q.show_on >= p_today) >= 30
       or (select count(*) from fans.quiz_source s where s.tried_at > p_now - interval '1 day') >= 40 then return; end if;
    with source as (
        select s.kind, s.item_id, s.fields,
               case s.kind when 'news' then (select n.site_id::integer from public.tnews n where n.news_id = s.item_id::bigint)
                           when 'event' then (select e.site_id::integer from public.tevent e where e.event_id = s.item_id::bigint)
                           else (select a.site_id from public.tartist a where a.artist_id = s.item_id::integer) end as site_id
        from fans.fn_public_translation_source_list(array['news', 'event', 'artist'], null) s
        where length(s.fields ->> 'body') >= 400
          and (s.kind <> 'event' or (select e.object_category from public.tevent e where e.event_id = s.item_id::bigint) = 'historical')
    ), used as (
        select s.site_id, count(*) as n from source s join fans.quiz_source x on x.kind = s.kind and x.item_id = s.item_id
        where x.outcome in ('used', 'working') group by s.site_id
    )
    select s.kind, s.item_id, coalesce(s.fields ->> 'title', fans.fn_public_quiz_source_title(s.kind, s.item_id, 'en')) as title,
           s.fields ->> 'body' as body into v
    from source s left join used u on u.site_id is not distinct from s.site_id
    where not exists (select from fans.quiz_source x where x.kind = s.kind and x.item_id = s.item_id)
    order by coalesce(u.n, 0), random() limit 1;
    if not found then return; end if;
    insert into fans.quiz_source (kind, item_id, outcome, tried_at) values (v.kind, v.item_id, 'working', p_now);
    return query select v.kind, v.item_id, v.title, v.body,
        array(select q.question from fans.quiz_question q order by q.quiz_id desc limit 60);
end $$;

-- What became of a text. p_outcome null: put it back, the problem was not the text.
create or replace function fans.fn_public_quiz_draft_close(p_kind text, p_item_id text, p_outcome text, p_note text)
returns void language sql security definer set search_path = '' as $$
    delete from fans.quiz_source s where p_outcome is null and s.kind = p_kind and s.item_id = p_item_id;
    update fans.quiz_source s set outcome = p_outcome, note = left(p_note, 300)
    where p_outcome is not null and s.kind = p_kind and s.item_id = p_item_id;
$$;

create or replace function fans.fn_public_quiz_draft_save(p_kind text, p_item_id text, p_question text, p_answers text[],
    p_correct integer, p_explanation text, p_quote text, p_now timestamptz)
returns bigint language sql security definer set search_path = '' as $$
    update fans.quiz_source s set outcome = 'used' where s.kind = p_kind and s.item_id = p_item_id;
    insert into fans.quiz_question (question, answers, correct, explanation, source_kind, source_id, source_quote, created_at, updated_at)
    values (p_question, p_answers, p_correct, p_explanation, p_kind, p_item_id, p_quote, p_now, p_now) returning quiz_id;
$$;

-- ---- Admin page (community section) ------------------------------------------------------------------------

-- Drafts: oldest first. Approved: today and later first, in order, then the past ones. Rejected: latest first.
-- langs: the languages it can be read in now.
create or replace function fans.fn_public_admin_quiz_list(p_actor_id uuid, p_status text, p_quiz_id bigint, p_today date)
returns table (quiz_id bigint, status text, show_on date, question text, answers text[], correct smallint, explanation text,
               source_kind text, source_id text, source_title text, source_quote text, by_ai boolean, langs text[], answered integer, answered_right integer)
language sql stable security definer set search_path = '' as $$
    select q.quiz_id, q.status, q.show_on, q.question, q.answers, q.correct, q.explanation, q.source_kind, q.source_id,
           case when q.source_kind is not null then fans.fn_public_quiz_source_title(q.source_kind, q.source_id, 'en') end,
           q.source_quote, q.created_by is null,
           array(select x.lang from fans.fn_public_translation_source_list(array['quiz'], q.quiz_id::text) s
                 join fans.translation x on x.kind = 'quiz' and x.item_id = s.item_id and x.source_hash = s.source_hash
                 where x.status = 'done' and x.fields is not null order by x.lang),
           (select count(*) from fans.quiz_answer a where a.quiz_id = q.quiz_id)::integer,
           (select count(*) from fans.quiz_answer a where a.quiz_id = q.quiz_id and a.choice = q.correct)::integer
    from fans.quiz_question q
    where fans.fn_public_admin_can(p_actor_id, 'community')
      and (p_quiz_id is null or q.quiz_id = p_quiz_id) and (p_status is null or q.status = p_status)
    order by q.show_on < p_today, case when q.show_on >= p_today then q.show_on end, q.show_on desc,
             case when q.status = 'draft' then q.quiz_id end, q.updated_at desc
    limit 100
$$;

-- Drafts waiting, days filled from today on, and the first day without a question.
create or replace function fans.fn_public_admin_quiz_counts(p_today date)
returns table (drafts integer, days_ready integer, next_free date)
language sql stable security definer set search_path = '' as $$
    select (select count(*) from fans.quiz_question q where q.status = 'draft')::integer,
           (select count(*) from fans.quiz_question q where q.status = 'approved' and q.show_on >= p_today)::integer,
           (select p_today + d from generate_series(0, 1000) d
            where not exists (select from fans.quiz_question q where q.show_on = p_today + d) order by d limit 1)
$$;

-- Writes a question (p_quiz_id null) or changes one; it keeps its status and day. Changing the text of an approved one has it
-- translated again. Outcome: ok, not_allowed or not_found.
create or replace function fans.fn_public_admin_quiz_save(p_actor_id uuid, p_quiz_id bigint, p_question text, p_answers text[],
    p_correct integer, p_explanation text, p_now timestamptz)
returns table (quiz_id bigint, outcome text) language plpgsql security definer set search_path = '' as $$
declare v_id bigint;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return query select null::bigint, 'not_allowed'; return; end if;
    if p_quiz_id is null then
        insert into fans.quiz_question (question, answers, correct, explanation, created_at, created_by, updated_at, updated_by)
        values (p_question, p_answers, p_correct, p_explanation, p_now, p_actor_id, p_now, p_actor_id)
        returning quiz_question.quiz_id into v_id;
    else
        update fans.quiz_question q set question = p_question, answers = p_answers, correct = p_correct, explanation = p_explanation,
            updated_at = p_now, updated_by = p_actor_id
        where q.quiz_id = p_quiz_id returning q.quiz_id into v_id;
    end if;
    return query select v_id, case when v_id is null then 'not_found' else 'ok' end;
end $$;

-- Approves a question for a day, or moves one whose day hasn't come. p_show_on null: the first free day, today included.
-- Outcome: ok, not_allowed, not_found, past (that day, or the question's own, is over or under way) or taken.
create or replace function fans.fn_public_admin_quiz_approve(p_actor_id uuid, p_quiz_id bigint, p_show_on date, p_today date, p_now timestamptz)
returns table (show_on date, outcome text) language plpgsql security definer set search_path = '' as $$
declare v_day date; v_old fans.quiz_question;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return query select null::date, 'not_allowed'; return; end if;
    perform pg_advisory_xact_lock(hashtext('fans.quiz'));
    select * into v_old from fans.quiz_question q where q.quiz_id = p_quiz_id for update;
    if not found then return query select null::date, 'not_found'; return; end if;
    v_day := coalesce(p_show_on, v_old.show_on, (select c.next_free from fans.fn_public_admin_quiz_counts(p_today) c));
    if v_day is not distinct from v_old.show_on then return query select v_day, 'ok'; return; end if;
    if v_day < p_today or v_old.show_on <= p_today then return query select v_day, 'past'; return; end if;
    if exists (select from fans.quiz_question q where q.show_on = v_day) then return query select v_day, 'taken'; return; end if;
    update fans.quiz_question q set status = 'approved', show_on = v_day, updated_at = p_now, updated_by = p_actor_id
    where q.quiz_id = p_quiz_id;
    return query select v_day, 'ok';
end $$;

-- Rejects a question, or puts it back among the drafts. It loses its day and the answers it got. Returns ok, not_allowed, not_found or invalid.
create or replace function fans.fn_public_admin_quiz_set_status(p_actor_id uuid, p_quiz_id bigint, p_status text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return 'not_allowed'; end if;
    if p_status is null or p_status not in ('draft', 'rejected') then return 'invalid'; end if;
    update fans.quiz_question q set status = p_status, show_on = null, updated_at = p_now, updated_by = p_actor_id where q.quiz_id = p_quiz_id;
    if not found then return 'not_found'; end if;
    delete from fans.quiz_answer a where a.quiz_id = p_quiz_id;
    return 'ok';
end $$;

-- A question's translations as they are now, to correct by hand.
create or replace function fans.fn_public_admin_quiz_translation_list(p_actor_id uuid, p_quiz_id bigint)
returns table (lang text, fields jsonb) language sql stable security definer set search_path = '' as $$
    select x.lang, x.fields
    from fans.fn_public_translation_source_list(array['quiz'], p_quiz_id::text) s
    join fans.translation x on x.kind = 'quiz' and x.item_id = s.item_id and x.source_hash = s.source_hash
    where x.status = 'done' and x.fields is not null and fans.fn_public_admin_can(p_actor_id, 'community')
$$;

-- Saves a translation written or corrected by a person. It stays until the English text changes. Only for approved questions.
create or replace function fans.fn_public_admin_quiz_translation_save(p_actor_id uuid, p_quiz_id bigint, p_lang text, p_fields jsonb, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v_hash text;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return 'not_allowed'; end if;
    if p_lang is null or p_lang not in ('ht', 'fr', 'es', 'pt', 'zh', 'ja') then return 'invalid'; end if;
    select s.source_hash into v_hash from fans.fn_public_translation_source_list(array['quiz'], p_quiz_id::text) s;
    if v_hash is null then return 'not_found'; end if;
    insert into fans.translation as t (kind, item_id, lang, status, source_hash, fields, claimed_at, updated_at)
    values ('quiz', p_quiz_id::text, p_lang, 'done', v_hash, p_fields, p_now, p_now)
    on conflict on constraint translation_pkey do update set status = 'done', source_hash = excluded.source_hash,
        fields = excluded.fields, error = null, updated_at = excluded.updated_at;
    return 'ok';
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_quiz\_%' or p.proname like 'fn\_public\_admin\_quiz\_%')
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
