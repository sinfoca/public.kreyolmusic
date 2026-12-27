-- Admin portal: create and edit articles (/admin/articles/new, /admin/articles/{id}). Writes public.tnews and
-- public.tnews_localized the same way the current kreyolmusic.com editor does, so both admins and the public
-- site keep working: publishing sets news_status and review_status to 'published', taking offline sets both
-- to 'unpublished_by_admin', and saving for review sets both to 'pending'. The current site's automatic
-- translations fill the other languages of published articles from the original text.
-- Requires 013_admin_articles.sql. Additive only: new functions in the "fans" schema. Only admins with the News
-- section (or owners) can save; the function checks it.
-- Rollback: database/fans/014_admin_article_editor.down.sql

begin;

-- One article for the editor, with its text in p_lang (else in its original language).
create or replace function fans.fn_public_admin_article_item(p_news_id bigint, p_lang text)
returns table (news_id bigint, site_id integer, subcategory_id integer, news_status text, review_status text,
               media_path text, hero_date date, is_breaking boolean, author_name text, created_at timestamptz,
               published_at timestamptz, lang text, title text, summary text, body text, original_lang text, langs text[])
language sql stable security definer set search_path = '' as $$
    select n.news_id::bigint, n.site_id::integer, n.article_subcategory_id::integer, n.news_status::text,
           n.review_status::text, case when n.news_media = 'i' then n.news_media_content end::text, n.hero_date,
           coalesce(n.news_is_breaking, false), nullif(btrim(p.display_name), '')::text, n.created_at, n.published_at,
           l.nl_lang::text, l.nl_title::text, l.nl_short_description::text, l.nl_description::text, o.nl_lang::text,
           (select coalesce(array_agg(distinct x.nl_lang order by x.nl_lang), '{}')::text[]
            from public.tnews_localized x where x.news_id = n.news_id and nullif(btrim(x.nl_title), '') is not null)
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

-- Creates (p_news_id null) or updates an article and its text in p_lang.
-- p_action: 'publish', 'review' (awaiting review), 'offline', or 'keep' (no status change; new articles await review).
-- p_set_media: false keeps the current image; true sets it to p_media_path (null removes it).
-- p_refresh_translations: when the original text changes, drop the other languages so they are translated again.
-- Returns the article id and 'ok', or null and 'not_allowed' / 'not_found' / 'invalid'.
create or replace function fans.fn_public_admin_article_save(p_actor_id uuid, p_news_id bigint, p_site_id integer,
    p_subcategory_id integer, p_lang text, p_title text, p_summary text, p_body text, p_set_media boolean,
    p_media_path text, p_hero_date date, p_breaking boolean, p_action text, p_refresh_translations boolean,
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
                                  article_subcategory_id, news_media, news_media_content, author_id, hero_date,
                                  created_at, published_at, published_by, reviewed_by)
        values (coalesce(p_site_id, 0), coalesce(v_status, 'pending'), coalesce(v_status, 'pending'),
                coalesce(p_breaking, false), v_sub_name, p_subcategory_id,
                case when p_set_media and p_media_path is not null then 'i' end,
                case when p_set_media then p_media_path end, p_actor_id, p_hero_date, p_now,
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

do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_admin_article_item', 'fn_public_admin_article_save')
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
