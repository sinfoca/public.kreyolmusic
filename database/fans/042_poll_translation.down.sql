-- Rollback of 042_poll_translation.sql: poll answers show as written again. Deploy the site's previous version first.
-- Threads with a poll are translated once more, without their answers.
begin;
drop function if exists fans.fn_public_translation_answer_list(bigint[], text);
-- As it was in 036_quiz.sql.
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
commit;
