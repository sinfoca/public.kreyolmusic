-- Kreyol Music community: one topic per thread, from a short list the admins control, and a list of threads that can
-- be filtered by topic and culture together. The topics (with their names in every language) live in fans.topic, so
-- the website and a future community app read the same list.
-- Requires 012_admin.sql. Additive only: one new table, one new column on fans.thread, new functions. The older
-- fn_public_social_thread_insert / _list stay, so the site's previous version keeps working after this runs:
-- run it BEFORE deploying the new version. Safe to run twice (topics edited by an admin are left as they are).
-- Rollback: database/fans/022_thread_topics.down.sql

begin;

create table if not exists fans.topic (
    topic_key   text primary key,                 -- in URLs (?topic=food) and never changed
    names       jsonb not null,                   -- {"en": "Music", "ht": "Mizik", ...}; a missing language shows English
    sort_order  integer not null default 0,
    is_active   boolean not null default true,    -- false: no longer offered; threads that have it keep it
    created_at  timestamptz not null default now(),
    updated_at  timestamptz not null default now(),
    constraint topic_key_format check (topic_key ~ '^[a-z][a-z0-9-]{0,39}$'),
    constraint topic_names check (jsonb_typeof(names) = 'object' and coalesce(btrim(names ->> 'en'), '') <> '')
);
alter table fans.topic enable row level security;
revoke all on fans.topic from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.topic from anon, authenticated;
    end if;
end $$;

insert into fans.topic (topic_key, sort_order, names) values
    ('music', 10, '{"en":"Music","ht":"Mizik","fr":"Musique","es":"Música","pt":"Música","zh":"音乐","ja":"音楽"}'),
    ('artists', 20, '{"en":"Artists","ht":"Atis","fr":"Artistes","es":"Artistas","pt":"Artistas","zh":"艺人","ja":"アーティスト"}'),
    ('events', 30, '{"en":"Events","ht":"Evènman","fr":"Événements","es":"Eventos","pt":"Eventos","zh":"活动","ja":"イベント"}'),
    ('food', 40, '{"en":"Food and recipes","ht":"Manje ak resèt","fr":"Cuisine et recettes","es":"Comida y recetas","pt":"Comida e receitas","zh":"美食与食谱","ja":"料理とレシピ"}'),
    ('language-history', 50, '{"en":"Language and history","ht":"Lang ak istwa","fr":"Langue et histoire","es":"Idioma e historia","pt":"Língua e história","zh":"语言与历史","ja":"言語と歴史"}'),
    ('travel', 60, '{"en":"Travel","ht":"Vwayaj","fr":"Voyage","es":"Viajes","pt":"Viagens","zh":"旅行","ja":"旅行"}'),
    ('business-jobs', 70, '{"en":"Business and jobs","ht":"Biznis ak travay","fr":"Affaires et emplois","es":"Negocios y empleo","pt":"Negócios e empregos","zh":"商业与招聘","ja":"ビジネスと仕事"}'),
    ('help', 80, '{"en":"Help and questions","ht":"Èd ak kesyon","fr":"Aide et questions","es":"Ayuda y preguntas","pt":"Ajuda e perguntas","zh":"求助与提问","ja":"ヘルプと質問"}')
on conflict (topic_key) do nothing;

-- Threads posted before topics existed have none.
alter table fans.thread add column if not exists topic_key text references fans.topic (topic_key);
create index if not exists thread_topic on fans.thread (topic_key, created_at desc);

-- ---- Reading and posting ---------------------------------------------------------------------------

-- Every topic in display order, hidden ones included (threads may still carry one).
create or replace function fans.fn_public_social_topic_list()
returns table (topic_key text, names jsonb, sort_order integer, is_active boolean)
language sql stable security definer set search_path = '' as $$
    select t.topic_key, t.names, t.sort_order, t.is_active from fans.topic t order by t.sort_order, t.topic_key
$$;

create or replace function fans.fn_public_social_thread_insert(p_member_id uuid, p_site_id integer, p_topic_key text,
    p_lang text, p_title text, p_body text, p_now timestamptz)
returns bigint language sql security definer set search_path = '' as $$
    insert into fans.thread (member_id, site_id, topic_key, lang, title, body, status, created_at, updated_at)
    values (p_member_id, p_site_id, p_topic_key, p_lang, p_title, p_body, 'inactive', p_now, p_now)
    returning thread_id
$$;

-- One thread (p_thread_id), or a page of threads: active ones plus the viewer's own, latest activity
-- first, optionally for one culture, one topic, or both.
create or replace function fans.fn_public_social_thread_list(p_thread_id bigint, p_viewer uuid, p_site_id integer,
    p_topic_key text, p_limit integer, p_offset integer)
returns table (thread_id bigint, member_id uuid, author_name text, site_id integer, lang text, title text, body text,
               status text, created_at timestamptz, reply_count integer, last_activity_at timestamptz, topic_key text)
language sql stable security definer set search_path = '' as $$
    select t.thread_id, t.member_id, coalesce(m.display_name, 'Fan'), t.site_id, t.lang, t.title, t.body, t.status,
           t.created_at, coalesce(c.n, 0)::integer, greatest(t.created_at, coalesce(c.last_at, t.created_at)), t.topic_key
    from fans.thread t
    join fans.member m on m.member_id = t.member_id
    left join lateral (
        select count(*) as n, max(x.created_at) as last_at
        from fans.comment x
        where x.target_type = 'thread' and x.target_id = t.thread_id and x.status = 'active') c on true
    where (p_thread_id is not null and t.thread_id = p_thread_id)
       or (p_thread_id is null and (t.status = 'active' or t.member_id = p_viewer)
           and (p_site_id is null or t.site_id = p_site_id)
           and (p_topic_key is null or t.topic_key = p_topic_key))
    order by 11 desc, t.thread_id desc
    limit p_limit offset p_offset
$$;

-- ---- The admins' topic list ------------------------------------------------------------------------

-- Adds a topic (p_is_new) or changes one's names, order and visibility. Topics are hidden, never deleted.
create or replace function fans.fn_public_admin_topic_save(p_actor_id uuid, p_topic_key text, p_is_new boolean,
    p_names jsonb, p_sort_order integer, p_is_active boolean, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return 'not_allowed'; end if;
    if p_topic_key !~ '^[a-z][a-z0-9-]{0,39}$' or coalesce(btrim(p_names ->> 'en'), '') = '' then return 'invalid'; end if;
    if p_is_new then
        insert into fans.topic (topic_key, names, sort_order, is_active, created_at, updated_at)
        values (p_topic_key, p_names, p_sort_order, p_is_active, p_now, p_now)
        on conflict (topic_key) do nothing;
        get diagnostics n = row_count;
        return case when n = 1 then 'ok' else 'invalid' end;
    end if;
    update fans.topic set names = p_names, sort_order = p_sort_order, is_active = p_is_active, updated_at = p_now
    where topic_key = p_topic_key;
    get diagnostics n = row_count;
    return case when n = 1 then 'ok' else 'not_found' end;
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_social_topic_list', 'fn_public_social_thread_insert',
            'fn_public_social_thread_list', 'fn_public_admin_topic_save')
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
