-- Admin portal: the article and event editors read and save hero_date_end, the last day on the home page.
-- Empty means the same day as hero_date. An end without a hero date, or before it, is refused.
-- Requires 014, 016, 020 and database/public/009_hero_functions.sql (the columns). Run before deploying the site version
-- that uses it; safe to run twice. The site version before it keeps working: hero_date_end is the last column of the two
-- item functions, and the save functions without p_hero_date_end stay (they leave hero_date_end as it is).
-- Rollback: database/fans/034_admin_hero_end.down.sql

begin;

-- Their list of columns changes, so they are dropped first.
drop function if exists fans.fn_public_admin_article_item(bigint, text);
drop function if exists fans.fn_public_admin_event_item(bigint, text);

create or replace function fans.fn_public_admin_article_item(p_news_id bigint, p_lang text)
returns table (news_id bigint, site_id integer, subcategory_id integer, news_status text, review_status text,
               media_path text, hero_date date, is_breaking boolean, author_name text, created_at timestamptz,
               published_at timestamptz, lang text, title text, summary text, body text, original_lang text, langs text[],
               hero_date_end date)
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.site_id::integer, n.article_subcategory_id::integer, n.news_status::text,
           n.review_status::text, case when n.news_media = 'i' then n.news_media_content end::text, n.hero_date,
           coalesce(n.news_is_breaking, false), nullif(btrim(p.display_name), '')::text, n.created_at, n.published_at,
           l.nl_lang::text, l.nl_title::text, l.nl_short_description::text, l.nl_description::text, o.nl_lang::text,
           (select coalesce(array_agg(distinct x.nl_lang order by x.nl_lang), '{}')::text[]
            from public.tnews_localized x where x.news_id = n.news_id and nullif(btrim(x.nl_title), '') is not null),
           n.hero_date_end
    from public.tnews n
    left join public.tprofile p on p.id = n.author_id
    left join lateral (
        select x.nl_lang from public.tnews_localized x where x.news_id = n.news_id
        order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id limit 1) o on true
    left join lateral (
        select x.* from public.tnews_localized x where x.news_id = n.news_id
        order by (x.nl_lang = p_lang) desc, (x.nl_lang = o.nl_lang) desc, x.nl_id limit 1) l on true
    where n.news_id = p_news_id;
$$;

create or replace function fans.fn_public_admin_article_save(p_actor_id uuid, p_news_id bigint, p_site_id integer,
    p_subcategory_id integer, p_lang text, p_title text, p_summary text, p_body text, p_set_media boolean,
    p_media_path text, p_hero_date date, p_hero_date_end date, p_breaking boolean, p_action text, p_refresh_translations boolean,
    p_now timestamptz)
returns table (news_id bigint, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id bigint := p_news_id;
    v_status text;
    v_original text;
    v_sub_name text;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'news') then
        return query select null::bigint, 'not_allowed'::text; return;
    end if;
    if p_action not in ('publish', 'review', 'offline', 'keep')
       or p_lang not in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')
       or nullif(btrim(p_title), '') is null or length(p_title) > 300
       or nullif(btrim(p_body), '') is null
       or (p_hero_date_end is not null and (p_hero_date is null or p_hero_date_end < p_hero_date))
       or (p_site_id is not null and p_site_id <> 0 and not exists (select from public.tsite s where s.site_id = p_site_id)) then
        return query select null::bigint, 'invalid'::text; return;
    end if;
    if p_subcategory_id is not null then
        select btrim(sc.articlesubcategory_name) into v_sub_name
        from public.tarticlesubcategory sc where sc.articlesubcategory_id = p_subcategory_id;
        if not found then return query select null::bigint, 'invalid'::text; return; end if;
    end if;

    v_status := case p_action when 'publish' then 'published' when 'review' then 'pending'
                              when 'offline' then 'unpublished_by_admin' end;

    if v_id is null then
        insert into public.tnews (site_id, news_status, review_status, news_is_breaking, object_category,
                                  article_subcategory_id, news_media, news_media_content, author_id, hero_date, hero_date_end,
                                  created_at, published_at, published_by, reviewed_by)
        values (coalesce(p_site_id, 0), coalesce(v_status, 'pending'), coalesce(v_status, 'pending'),
                coalesce(p_breaking, false), v_sub_name, p_subcategory_id,
                case when p_set_media and p_media_path is not null then 'i' end,
                case when p_set_media then p_media_path end, p_actor_id, p_hero_date, p_hero_date_end, p_now,
                case when v_status = 'published' then p_now end,
                case when v_status = 'published' then p_actor_id end,
                case when v_status = 'published' then p_actor_id end)
        returning tnews.news_id into v_id;
        insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_short_description, nl_description,
                                            is_original_text, created_at)
        values (v_id, p_lang, btrim(p_title), nullif(btrim(p_summary), ''), p_body, true, p_now);
        return query select v_id, 'ok'::text; return;
    end if;

    update public.tnews n set
        site_id = coalesce(p_site_id, 0),
        article_subcategory_id = p_subcategory_id,
        object_category = v_sub_name,
        news_is_breaking = coalesce(p_breaking, false),
        hero_date = p_hero_date,
        hero_date_end = p_hero_date_end,
        news_media = case when p_set_media then case when p_media_path is not null then 'i' end else n.news_media end,
        news_media_content = case when p_set_media then p_media_path else n.news_media_content end,
        news_status = coalesce(v_status, n.news_status),
        review_status = coalesce(v_status, n.review_status),
        published_at = case when v_status = 'published' then coalesce(n.published_at, p_now) else n.published_at end,
        published_by = case when v_status = 'published' then coalesce(n.published_by, p_actor_id) else n.published_by end,
        reviewed_by = case when v_status is not null then p_actor_id else n.reviewed_by end
    where n.news_id = v_id;
    if not found then return query select null::bigint, 'not_found'::text; return; end if;

    select x.nl_lang into v_original from public.tnews_localized x where x.news_id = v_id
    order by coalesce(x.is_original_text, false) desc, (x.nl_lang = 'en') desc, x.nl_id limit 1;

    update public.tnews_localized x set nl_title = btrim(p_title), nl_short_description = nullif(btrim(p_summary), ''),
                                        nl_description = p_body
    where x.news_id = v_id and x.nl_lang = p_lang;
    if not found then
        insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_short_description, nl_description,
                                            is_original_text, created_at)
        values (v_id, p_lang, btrim(p_title), nullif(btrim(p_summary), ''), p_body, v_original is null, p_now);
    end if;

    if p_refresh_translations and (v_original is null or v_original = p_lang) then
        delete from public.tnews_localized x where x.news_id = v_id and x.nl_lang <> p_lang;
    end if;
    return query select v_id, 'ok'::text;
end $$;

create or replace function fans.fn_public_admin_event_item(p_event_id bigint, p_lang text)
returns table (event_id bigint, site_id integer, kind text, show_id integer, state text, date_start date, date_end date,
               hero_date date, media_url text, action_url text, x_url text, instagram_url text, facebook_url text,
               tiktok_url text, author_name text, created_at timestamptz, lang text, title text, summary text,
               body text, action_text text, original_lang text, langs text[],
               hero_date_end date)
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
            from public.tevent_localized x where x.event_id = e.event_id and nullif(btrim(x.el_title), '') is not null),
           e.hero_date_end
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

create or replace function fans.fn_public_admin_event_save(p_actor_id uuid, p_event_id bigint, p_site_id integer,
    p_kind text, p_show_id integer, p_date_start date, p_date_end date, p_hero_date date, p_hero_date_end date, p_lang text, p_title text,
    p_summary text, p_body text, p_action_text text, p_action_url text, p_x_url text, p_instagram_url text,
    p_facebook_url text, p_tiktok_url text, p_set_media boolean, p_media_url text, p_action text,
    p_refresh_translations boolean, p_now timestamptz)
returns table (event_id bigint, outcome text)
language plpgsql security definer set search_path = '' as $$
declare
    v_id bigint := p_event_id;
    v_site smallint := coalesce(p_site_id, 0)::smallint;
    v_original text;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'events') then
        return query select null::bigint, 'not_allowed'::text; return;
    end if;
    if p_action not in ('publish', 'review', 'offline', 'keep')
       or p_kind not in ('event', 'historical', 'show', 'cultural')
       or p_lang not in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')
       or nullif(btrim(p_title), '') is null or length(p_title) > 300
       or nullif(btrim(p_summary), '') is null
       or p_date_start is null or (p_date_end is not null and p_date_end < p_date_start)
       or (p_hero_date_end is not null and (p_hero_date is null or p_hero_date_end < p_hero_date))
       or (p_kind = 'show' and not exists (select from public.tshow s where s.show_id = p_show_id))
       or (v_site <> 0 and not exists (select from public.tsite s where s.site_id = v_site)) then
        return query select null::bigint, 'invalid'::text; return;
    end if;

    if v_id is null then
        insert into public.tevent (site_id, event_status, review_status, event_is_breaking, event_date_start,
                                   event_date_end, object_category, object_category_id, event_media, event_media_content,
                                   event_action_url, event_x_url, event_instagram_url, event_facebook_url, event_tiktok_url,
                                   event_date_day, event_date_month, author_id, hero_date, hero_date_end, created_at)
        values (v_site,
                case p_action when 'offline' then 'unpublished_by_admin' else 'ac' end,
                case p_action when 'publish' then 'published' when 'offline' then 'unpublished_by_admin' else 'pending' end,
                false, p_date_start, p_date_end, p_kind, case when p_kind = 'show' then p_show_id end,
                case when p_set_media and p_media_url is not null then 'image' end,
                case when p_set_media then p_media_url end,
                nullif(btrim(p_action_url), ''), nullif(btrim(p_x_url), ''), nullif(btrim(p_instagram_url), ''),
                nullif(btrim(p_facebook_url), ''), nullif(btrim(p_tiktok_url), ''),
                extract(day from p_date_start)::smallint, extract(month from p_date_start)::smallint,
                p_actor_id, p_hero_date, p_hero_date_end, p_now)
        returning tevent.event_id into v_id;
        insert into public.tevent_localized (site_id, event_id, el_lang, el_title, el_short_description, el_description,
                                             el_action_text, is_original_version, created_at)
        values (v_site, v_id, p_lang, btrim(p_title), btrim(p_summary), nullif(btrim(coalesce(p_body, '')), ''),
                nullif(btrim(coalesce(p_action_text, '')), ''), true, p_now);
        return query select v_id, 'ok'::text; return;
    end if;

    update public.tevent e set
        site_id = v_site,
        object_category = p_kind,
        object_category_id = case when p_kind = 'show' then p_show_id
                                  when lower(e.object_category) = 'show' then null else e.object_category_id end,
        event_date_start = p_date_start,
        event_date_end = p_date_end,
        event_date_day = extract(day from p_date_start)::smallint,
        event_date_month = extract(month from p_date_start)::smallint,
        hero_date = p_hero_date,
        hero_date_end = p_hero_date_end,
        event_action_url = nullif(btrim(p_action_url), ''),
        event_x_url = nullif(btrim(p_x_url), ''),
        event_instagram_url = nullif(btrim(p_instagram_url), ''),
        event_facebook_url = nullif(btrim(p_facebook_url), ''),
        event_tiktok_url = nullif(btrim(p_tiktok_url), ''),
        event_media = case when p_set_media then case when p_media_url is not null then 'image' end else e.event_media end,
        event_media_content = case when p_set_media then p_media_url else e.event_media_content end,
        event_status = case p_action when 'publish' then 'ac' when 'offline' then 'unpublished_by_admin'
                                     when 'review' then case when lower(e.event_status) = 'deleted' then 'ac' else e.event_status end
                                     else e.event_status end,
        review_status = case p_action when 'publish' then 'published' when 'offline' then 'unpublished_by_admin'
                                      when 'review' then 'pending' else e.review_status end
    where e.event_id = v_id;
    if not found then return query select null::bigint, 'not_found'::text; return; end if;

    select x.el_lang into v_original from public.tevent_localized x where x.event_id = v_id
    order by coalesce(x.is_original_version, false) desc, (x.el_lang = 'en') desc, x.el_id limit 1;

    update public.tevent_localized x set el_title = btrim(p_title), el_short_description = btrim(p_summary),
           el_description = nullif(btrim(coalesce(p_body, '')), ''),
           el_action_text = nullif(btrim(coalesce(p_action_text, '')), ''), site_id = v_site
    where x.event_id = v_id and x.el_lang = p_lang;
    if not found then
        insert into public.tevent_localized (site_id, event_id, el_lang, el_title, el_short_description, el_description,
                                             el_action_text, is_original_version, created_at)
        values (v_site, v_id, p_lang, btrim(p_title), btrim(p_summary), nullif(btrim(coalesce(p_body, '')), ''),
                nullif(btrim(coalesce(p_action_text, '')), ''), v_original is null, p_now);
    end if;
    update public.tevent_localized x set site_id = v_site where x.event_id = v_id and x.site_id is distinct from v_site;

    if p_refresh_translations and (v_original is null or v_original = p_lang) then
        delete from public.tevent_localized x where x.event_id = v_id and x.el_lang <> p_lang;
    end if;
    return query select v_id, 'ok'::text;
end $$;

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_admin_article_item', 'fn_public_admin_article_save',
            'fn_public_admin_event_item', 'fn_public_admin_event_save')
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
