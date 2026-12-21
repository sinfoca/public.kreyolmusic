-- Minimal copy of the production public tables the app reads, for local integration tests only.
-- Column names and types match production (checked 2026-12-21). Not a migration.
do $$ begin
  if not exists (select from pg_roles where rolname = 'anon') then create role anon nologin; end if;
  if not exists (select from pg_roles where rolname = 'authenticated') then create role authenticated nologin; end if;
end $$;

create table if not exists public.tsite (site_id integer primary key, site_key varchar, site_status varchar,
  site_name varchar, site_desc text, site_cdn_url text, site_logo_url text, site_languages varchar,
  site_logo_hero_url text, site_short_summary text);
create table if not exists public.tprofile (id uuid primary key, display_name text);
create table if not exists public.tarticlecategory (articlecategory_id integer primary key,
  articlecategory_name varchar, articlecategory_status text);
create table if not exists public.tarticlecategory_localized (cl_id bigserial primary key,
  articlecategory_id bigint, cl_lang text, cl_title text);
create table if not exists public.tarticlesubcategory (articlesubcategory_id integer primary key,
  articlecategory_id integer, articlesubcategory_name text, articlesubcategory_status text);
create table if not exists public.tarticlesubcategory_localized (asc_id bigserial primary key,
  articlecategory_id bigint, asc_lang text, asc_title text, articlesubcategory_id integer);
create table if not exists public.tnews (news_id bigint primary key, site_id smallint, news_status text,
  news_media text, news_media_content text, author_id uuid, review_status text,
  article_subcategory_id integer, published_at timestamptz);
create table if not exists public.tnews_localized (nl_id bigserial primary key, nl_lang text,
  nl_short_description text, nl_description text, nl_title text not null, news_id smallint,
  is_original_text boolean, unique (news_id, nl_lang));
create table if not exists public.tevent (event_id bigint primary key, site_id smallint, event_status text,
  event_is_breaking boolean, event_date_start timestamp, event_date_end timestamp, object_category text,
  object_category_id integer, event_media text, event_media_content text, event_action_url text,
  event_attribute_1 text, created_at timestamptz default now(), event_date_day smallint, event_date_month smallint,
  event_x_url text, event_instagram_url text, event_facebook_url text, event_tiktok_url text,
  author_id uuid, review_status text, hero_date date);
create table if not exists public.tevent_localized (el_id bigserial primary key, site_id smallint, event_id bigint,
  el_lang text, el_title text, el_short_description text, el_description text, el_action_text text,
  created_at timestamptz default now(), is_original_version boolean);
