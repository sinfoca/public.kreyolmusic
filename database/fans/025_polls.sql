-- Kreyol Music community: a poll on a thread. The thread's title is the question; a poll adds 2 to 6 answers, and
-- each fan picks one (and can change it). Votes carry no text, so they count at once; the answers are read and approved
-- together with the thread, so adding or changing a poll on an approved thread sends the thread back for review
-- (unless a moderator does it). Once someone has voted the answers can no longer change.
-- Requires 022_thread_topics.sql. Additive only: two new tables and new functions; the older thread_insert stays, so the
-- site's previous version keeps working after this runs: run it BEFORE deploying the new version. Safe to run twice.
-- Rollback: database/fans/025_polls.down.sql

begin;

create table if not exists fans.poll_option (
    option_id   bigint generated always as identity primary key,
    thread_id   bigint not null references fans.thread (thread_id) on delete cascade,
    position    smallint not null,
    label       text not null,
    unique (thread_id, position),
    unique (thread_id, option_id),
    constraint poll_option_position check (position between 1 and 6),
    constraint poll_option_label check (length(btrim(label)) between 1 and 80)
);

-- One vote per fan and thread. The pair of columns makes sure the answer belongs to that thread.
create table if not exists fans.poll_vote (
    thread_id   bigint not null,
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    option_id   bigint not null,
    created_at  timestamptz not null default now(),
    updated_at  timestamptz not null default now(),
    primary key (thread_id, member_id),
    foreign key (thread_id, option_id) references fans.poll_option (thread_id, option_id) on delete cascade
);
create index if not exists poll_vote_option on fans.poll_vote (thread_id, option_id);
create index if not exists poll_vote_member on fans.poll_vote (member_id);

alter table fans.poll_option enable row level security;
alter table fans.poll_vote enable row level security;
revoke all on fans.poll_option, fans.poll_vote from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.poll_option, fans.poll_vote from anon, authenticated;
    end if;
end $$;

-- ---- Reading ---------------------------------------------------------------------------------------

-- The answers of these threads' polls in order, with how many active fans picked each and whether p_viewer did
-- (never who else). Threads without a poll return nothing.
create or replace function fans.fn_public_social_poll_list(p_thread_ids bigint[], p_viewer uuid)
returns table (thread_id bigint, option_id bigint, label text, vote_count integer, is_mine boolean)
language sql stable security definer set search_path = '' as $$
    select o.thread_id, o.option_id, o.label, count(m.member_id)::integer,
           coalesce(bool_or(m.member_id = p_viewer), false)
    from fans.poll_option o
    left join fans.poll_vote v on v.thread_id = o.thread_id and v.option_id = o.option_id
    left join fans.member m on m.member_id = v.member_id and m.status = 'active'
    where o.thread_id = any (p_thread_ids)
    group by o.thread_id, o.option_id, o.label, o.position
    order by o.thread_id, o.position
$$;

-- ---- Posting and voting ----------------------------------------------------------------------------

-- A new thread with its poll, in one step. p_poll_options may be empty: no poll.
create or replace function fans.fn_public_social_thread_insert(p_member_id uuid, p_site_id integer, p_topic_key text,
    p_lang text, p_title text, p_body text, p_poll_options text[], p_now timestamptz)
returns bigint language plpgsql security definer set search_path = '' as $$
declare v_id bigint;
begin
    insert into fans.thread (member_id, site_id, topic_key, lang, title, body, status, created_at, updated_at)
    values (p_member_id, p_site_id, p_topic_key, p_lang, p_title, p_body, 'inactive', p_now, p_now)
    returning thread_id into v_id;
    insert into fans.poll_option (thread_id, position, label)
    select v_id, o.n, o.label from unnest(p_poll_options) with ordinality as o (label, n);
    return v_id;
end $$;

-- Adds a poll to a thread, or replaces its answers while nobody has voted. For the thread's author, whose thread then
-- waits for approval again, and for moderators. Returns ok, invalid, not_found, not_allowed or voted.
create or replace function fans.fn_public_social_poll_save(p_thread_id bigint, p_member_id uuid, p_options text[],
    p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v_author uuid; v_moderator boolean;
begin
    if coalesce(cardinality(p_options), 0) not between 2 and 6 then return 'invalid'; end if;
    select t.member_id into v_author from fans.thread t where t.thread_id = p_thread_id for update;
    if not found then return 'not_found'; end if;
    select m.role in ('moderator', 'admin') into v_moderator
    from fans.member m where m.member_id = p_member_id and m.status = 'active';
    if not found or not (v_moderator or v_author = p_member_id) then return 'not_allowed'; end if;
    if exists (select from fans.poll_vote v where v.thread_id = p_thread_id) then return 'voted'; end if;

    delete from fans.poll_option o where o.thread_id = p_thread_id;
    insert into fans.poll_option (thread_id, position, label)
    select p_thread_id, o.n, o.label from unnest(p_options) with ordinality as o (label, n);
    if not v_moderator then
        update fans.thread t set status = 'inactive', updated_at = p_now where t.thread_id = p_thread_id;
    end if;
    return 'ok';
end $$;

-- Records a fan's answer, or moves it to another one. False when the answer isn't one of that thread's.
create or replace function fans.fn_public_social_poll_vote(p_thread_id bigint, p_member_id uuid, p_option_id bigint,
    p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    -- The same lock as poll_save, so a vote can't land while the answers are being replaced.
    perform from fans.thread t where t.thread_id = p_thread_id for share;
    insert into fans.poll_vote as v (thread_id, member_id, option_id, created_at, updated_at)
    select o.thread_id, p_member_id, o.option_id, p_now, p_now
    from fans.poll_option o where o.thread_id = p_thread_id and o.option_id = p_option_id
    on conflict (thread_id, member_id) do update set option_id = excluded.option_id, updated_at = excluded.updated_at;
    return found;
end $$;

-- A fan's votes and the polls they wrote, for their data download.
create or replace function fans.fn_public_social_poll_export(p_member_id uuid)
returns jsonb language sql stable security definer set search_path = '' as $$
    select jsonb_build_object(
        'votes', coalesce((select jsonb_agg(jsonb_build_object('thread_id', v.thread_id, 'question', t.title,
                'answer', o.label, 'voted_at', v.updated_at) order by v.created_at)
            from fans.poll_vote v join fans.poll_option o on o.option_id = v.option_id
            join fans.thread t on t.thread_id = v.thread_id where v.member_id = p_member_id), '[]'::jsonb),
        'polls', coalesce((select jsonb_agg(p.poll order by p.thread_id) from (
            select t.thread_id, jsonb_build_object('thread_id', t.thread_id, 'question', t.title,
                'answers', jsonb_agg(o.label order by o.position)) as poll
            from fans.thread t join fans.poll_option o on o.thread_id = t.thread_id
            where t.member_id = p_member_id group by t.thread_id) p), '[]'::jsonb))
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_social_poll_list', 'fn_public_social_thread_insert',
            'fn_public_social_poll_save', 'fn_public_social_poll_vote', 'fn_public_social_poll_export')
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
