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
create table if not exists public.tartist (artist_id smallint primary key, site_id integer, artist_name varchar,
  artist_created_at timestamptz, artist_is_solo boolean, artist_img_url text, artist_desc text, created_at timestamp,
  artist_type varchar, artist_status text, artist_position text, artist_action_url text, artist_spotify_url text,
  artist_youtube_url text, artist_applepodcast_url text, artist_instagram_url text, artist_facebook_url text,
  artist_tiktok_url text, artist_x_url text, artist_website_url text, artist_subtype text,
  artist_collaborating boolean, artist_linkedin text);
create table if not exists public.tartist_localized (al_id smallserial primary key, artist_id smallint, al_lang text,
  al_description text, created_at timestamptz default now(), is_original_version boolean);
create table if not exists public.tartistrole (ar_id bigint primary key, ar_status text, ar_key text,
  created_at timestamptz default now(), ar_is_staff boolean, ar_title text, ar_order smallint);
create table if not exists public.tartistrole_localized (arl_id bigserial primary key, arl_lang text, arl_title text,
  created_at timestamptz default now(), ar_id bigint);
create table if not exists public.tartistrolelink (arlink_id bigserial primary key, artist_id bigint, ar_id bigint,
  arlink_status text, created_at timestamptz default now(), arlink_is_primary boolean);
create table if not exists public.trelease (release_id bigint primary key, site_id smallint, release_status varchar,
  release_type varchar, release_title varchar, release_desc text, release_cover_url text, release_date date,
  created_at timestamptz default now(), release_key text, label_id bigint, release_primary_url text, release_order integer,
  release_featuring_start_date date, release_featuring_end_date date);
create table if not exists public.ttrack (track_id integer primary key, release_id integer, site_id integer,
  track_title varchar, track_duration_seconds integer, created_at timestamp, track_external_platform_url1 text,
  track_status text);
create table if not exists public.ttrackartist (ta_id bigserial primary key, track_id integer, artist_id integer,
  ta_desc text, created_at timestamptz default now(), is_featured boolean);
create table if not exists public.tlabel (label_id integer primary key, site_id integer, label_status varchar,
  label_name varchar, label_desc text, label_logo_url varchar, label_order integer);
create table if not exists public.tshow (show_id integer primary key, site_id integer, show_status varchar,
  show_type varchar, show_title varchar, show_desc text, show_cover_url text, host_artist_id integer,
  show_language varchar, created_at timestamp default now(), show_url text, show_url_is_internal boolean);
create table if not exists public.tshow_episode (episode_id integer primary key, show_id integer, site_id integer,
  episode_status varchar, episode_title varchar, episode_desc text, episode_number integer, season_number integer,
  audio_url text, video_url text, cover_url text, published_at timestamp, duration_seconds integer,
  created_at timestamp default now());
alter table public.tprofile add column if not exists avatar_url text, add column if not exists bio text,
  add column if not exists role text, add column if not exists category text[];
create table if not exists public.tsite_localized (sl_id bigserial primary key, created_at timestamptz default now(),
  sl_lang varchar, sl_title text, sl_description text, site_id integer, sl_food text, sl_music_type text,
  sl_population_total text, sl_sports text, sl_short_description text);

-- Supabase Auth's tables (only the columns the admin functions use).
create schema if not exists auth;
create table if not exists auth.users (id uuid primary key, email varchar(255));
alter table auth.users add column if not exists instance_id uuid, add column if not exists aud varchar, add column if not exists role varchar,
  add column if not exists encrypted_password varchar, add column if not exists email_confirmed_at timestamptz,
  add column if not exists confirmation_token varchar, add column if not exists recovery_token varchar,
  add column if not exists email_change_token_new varchar, add column if not exists email_change varchar,
  add column if not exists raw_app_meta_data jsonb, add column if not exists raw_user_meta_data jsonb,
  add column if not exists created_at timestamptz, add column if not exists updated_at timestamptz;
create table if not exists auth.identities (id uuid primary key default gen_random_uuid(), provider_id text not null, user_id uuid not null,
  identity_data jsonb not null, provider text not null, last_sign_in_at timestamptz, created_at timestamptz, updated_at timestamptz);
create table if not exists auth.sessions (id uuid primary key default gen_random_uuid(), user_id uuid not null);
alter table public.tnews add column if not exists created_at timestamptz default now();
alter table public.tnews add column if not exists news_is_breaking boolean, add column if not exists object_category text,
  add column if not exists reviewed_by uuid, add column if not exists published_by uuid, add column if not exists hero_date date;
create sequence if not exists public.tnews_id_seq start 5000;
alter table public.tnews alter column news_id set default nextval('public.tnews_id_seq');
alter table public.tnews_localized add column if not exists created_at timestamptz not null default now();
create sequence if not exists public.tevent_id_seq start 5000;
alter table public.tevent alter column event_id set default nextval('public.tevent_id_seq');
create sequence if not exists public.tartist_id_seq start 500;
alter table public.tartist alter column artist_id set default nextval('public.tartist_id_seq');
create sequence if not exists public.trelease_id_seq start 5000;
alter table public.trelease alter column release_id set default nextval('public.trelease_id_seq');
create sequence if not exists public.ttrack_id_seq start 50000;
alter table public.ttrack alter column track_id set default nextval('public.ttrack_id_seq');
alter table public.tprofile add column if not exists language text, add column if not exists site_id integer,
  add column if not exists notify_articles boolean, add column if not exists created_at timestamptz default now(),
  add column if not exists updated_at timestamptz;
