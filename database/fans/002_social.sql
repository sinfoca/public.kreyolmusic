-- Kreyol Music fan portal: comments, emoji reactions, community threads, moderation.
-- Requires 001_fans_schema.sql. Additive only: touches no table outside the "fans" schema.
-- Safe to run twice. Rollback: database/fans/002_social.down.sql
--
-- Rule from the owner: every comment, thread and reply starts INACTIVE and is visible to the
-- public only after an admin or moderator sets it ACTIVE. They can switch it back at any time.
-- Reactions (emoji likes) carry no text and show immediately.

begin;

-- Who may moderate ---------------------------------------------------------------------------
alter table fans.member add column if not exists role text not null default 'fan';
do $$ begin
    alter table fans.member add constraint member_role check (role in ('fan', 'moderator', 'admin'));
exception when duplicate_object then null; end $$;

-- Community threads (the social page) -----------------------------------------------------------
create table if not exists fans.thread (
    thread_id     bigint generated always as identity primary key,
    member_id     uuid not null references fans.member (member_id) on delete cascade,
    site_id       integer references public.tsite (site_id) on delete set null,
    lang          text not null default 'en',
    title         text not null,
    body          text not null,
    status        text not null default 'inactive',
    created_at    timestamptz not null default now(),
    updated_at    timestamptz not null default now(),
    moderated_by  uuid references fans.member (member_id) on delete set null,
    moderated_at  timestamptz,
    constraint thread_status check (status in ('active', 'inactive')),
    constraint thread_lang check (lang in ('en', 'ht', 'fr', 'es', 'pt', 'zh', 'ja')),
    constraint thread_title_len check (length(btrim(title)) between 3 and 140),
    constraint thread_body_len check (length(btrim(body)) between 1 and 5000)
);
create index if not exists thread_status_created on fans.thread (status, created_at desc);
create index if not exists thread_member on fans.thread (member_id, created_at desc);

-- Comments on articles, events and threads (a reply to a thread is a comment on it) -----------
create table if not exists fans.comment (
    comment_id    bigint generated always as identity primary key,
    target_type   text not null,
    target_id     bigint not null,
    member_id     uuid not null references fans.member (member_id) on delete cascade,
    body          text not null,
    status        text not null default 'inactive',
    created_at    timestamptz not null default now(),
    updated_at    timestamptz not null default now(),
    moderated_by  uuid references fans.member (member_id) on delete set null,
    moderated_at  timestamptz,
    constraint comment_target_type check (target_type in ('news', 'event', 'thread')),
    constraint comment_status check (status in ('active', 'inactive')),
    constraint comment_body_len check (length(btrim(body)) between 1 and 2000)
);
create index if not exists comment_target on fans.comment (target_type, target_id, status, comment_id);
create index if not exists comment_member on fans.comment (member_id, created_at desc);
create index if not exists comment_inactive on fans.comment (created_at) where status = 'inactive';

-- Emoji reactions: one row per fan, target and emoji (toggle on/off) ---------------------------
create table if not exists fans.reaction (
    target_type  text not null,
    target_id    bigint not null,
    member_id    uuid not null references fans.member (member_id) on delete cascade,
    emoji        text not null,
    created_at   timestamptz not null default now(),
    primary key (target_type, target_id, member_id, emoji),
    constraint reaction_target_type check (target_type in ('news', 'event', 'thread')),
    constraint reaction_emoji check (emoji in ('like', 'love', 'fire', 'clap', 'laugh'))
);
create index if not exists reaction_member on fans.reaction (member_id);

-- Lock down, like the rest of the schema ------------------------------------------------------
alter table fans.thread   enable row level security;
alter table fans.comment  enable row level security;
alter table fans.reaction enable row level security;
revoke all on fans.thread, fans.comment, fans.reaction from public, anon, authenticated;

commit;

-- Grants for the web app role (run with the role setup in 001, once the role exists):
--   grant select, insert, update on fans.thread, fans.comment to kreyol_web;
--   grant select, insert, delete on fans.reaction to kreyol_web;
--
-- Make someone a moderator (they must have signed in once):
--   update fans.member set role = 'admin' where email = 'someone@example.com';
