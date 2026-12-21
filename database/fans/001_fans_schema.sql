-- Kreyol Music fan portal: passwordless email-code login.
-- Creates the "fans" schema in the production Supabase project (fuspgzahuygrmwdrwrts).
-- Additive only: touches no existing table. Safe to run twice.
-- Rollback: database/fans/001_fans_schema.down.sql

begin;

create schema if not exists fans;
comment on schema fans is 'Fan portal members and their email-code logins. Used by the ASP.NET Core app only; not exposed through the Supabase API.';

-- Members --------------------------------------------------------------------------------------
create table if not exists fans.member (
    member_id          uuid primary key default gen_random_uuid(),
    email              text not null,
    display_name       text,
    lang               text not null default 'en',
    site_id            integer references public.tsite (site_id) on delete set null,
    status             text not null default 'pending',
    created_at         timestamptz not null default now(),
    updated_at         timestamptz not null default now(),
    verified_at        timestamptz,
    last_login_at      timestamptz,
    terms_accepted_at  timestamptz,
    constraint member_email_lower check (email = lower(email)),
    constraint member_email_shape check (length(email) between 3 and 254 and position('@' in email) > 1),
    constraint member_status check (status in ('pending', 'active', 'suspended')),
    constraint member_lang check (lang in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')),
    constraint member_display_name check (display_name is null or length(btrim(display_name)) between 2 and 60)
);
create unique index if not exists member_email_key on fans.member (email);

-- One-time sign-in codes (stored as HMAC, never in clear) ------------------------------------
create table if not exists fans.login_code (
    code_id      bigint generated always as identity primary key,
    email        text not null,
    code_hash    bytea not null,
    created_at   timestamptz not null default now(),
    expires_at   timestamptz not null,
    attempts     smallint not null default 0,
    consumed_at  timestamptz,
    ip           inet,
    user_agent   text,
    constraint login_code_email_lower check (email = lower(email)),
    constraint login_code_hash_len check (octet_length(code_hash) = 32)
);
create index if not exists login_code_email_created on fans.login_code (email, created_at desc);
create index if not exists login_code_ip_created on fans.login_code (ip, created_at desc);

-- Refresh tokens (SHA-256 of the token; the token itself only lives in the fan's cookie) ----
create table if not exists fans.refresh_token (
    token_id     bigint generated always as identity primary key,
    member_id    uuid not null references fans.member (member_id) on delete cascade,
    token_hash   bytea not null,
    family_id    uuid not null,
    created_at   timestamptz not null default now(),
    expires_at   timestamptz not null,
    revoked_at   timestamptz,
    ip           inet,
    user_agent   text,
    constraint refresh_token_hash_len check (octet_length(token_hash) = 32)
);
create unique index if not exists refresh_token_hash_key on fans.refresh_token (token_hash);
create index if not exists refresh_token_member on fans.refresh_token (member_id) where revoked_at is null;
create index if not exists refresh_token_family on fans.refresh_token (family_id);

-- Security log -------------------------------------------------------------------------------
create table if not exists fans.audit_log (
    log_id      bigint generated always as identity primary key,
    member_id   uuid references fans.member (member_id) on delete set null,
    email       text,
    event       text not null,
    ip          inet,
    user_agent  text,
    detail      text,
    created_at  timestamptz not null default now()
);
create index if not exists audit_log_member_created on fans.audit_log (member_id, created_at desc);
create index if not exists audit_log_created on fans.audit_log (created_at desc);

-- Lock the schema down -----------------------------------------------------------------------
-- RLS on with no policies: the Supabase API roles (anon, authenticated) can read nothing here,
-- even if the schema is ever exposed by mistake. The web app uses its own role (see below).
alter table fans.member        enable row level security;
alter table fans.login_code    enable row level security;
alter table fans.refresh_token enable row level security;
alter table fans.audit_log     enable row level security;

revoke all on schema fans from public, anon, authenticated;
revoke all on all tables in schema fans from public, anon, authenticated;

commit;

-- Web app database role (run once, separately, replacing the password) ------------------------
-- The ASP.NET Core app should connect as this role, not as "postgres".
--
--   create role kreyol_web login password '<long random password>';
--   grant usage on schema public to kreyol_web;
--   grant select on public.tsite, public.tsite_localized, public.tnews, public.tnews_localized,
--         public.tarticlecategory, public.tarticlecategory_localized,
--         public.tarticlesubcategory, public.tarticlesubcategory_localized, public.tprofile
--         to kreyol_web;
--   grant usage on schema fans to kreyol_web;
--   grant select, insert, update on fans.member, fans.login_code, fans.refresh_token to kreyol_web;
--   grant insert on fans.audit_log to kreyol_web;
--   grant usage on all sequences in schema fans to kreyol_web;
--   alter role kreyol_web bypassrls;   -- or add explicit policies for kreyol_web instead
