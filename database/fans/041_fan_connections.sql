-- Fans talking to each other: notifications under a bell, fan pages that other fans can follow, blocking, reports, and replies
-- that go live at once for fans the site trusts. Also a third email: "someone replied to you".
-- Requires the files before it. Additive: new tables, columns, triggers and functions. Three email functions return one more
-- column at the end, which the site's previous version ignores, so run it BEFORE deploying the new version. Safe to run twice.
-- Rollback: database/fans/041_fan_connections.down.sql

begin;

-- ---- Tables ------------------------------------------------------------------------------------------------

create table if not exists fans.fan_follow (
    follower_id  uuid not null references fans.member (member_id) on delete cascade,
    fan_id       uuid not null references fans.member (member_id) on delete cascade,
    created_at   timestamptz not null,
    primary key (follower_id, fan_id),
    constraint fan_follow_other check (follower_id <> fan_id)
);
create index if not exists fan_follow_fan on fans.fan_follow (fan_id);

-- A blocked fan can't follow the one who blocked them, and never appears under their bell.
create table if not exists fans.fan_block (
    member_id   uuid not null references fans.member (member_id) on delete cascade,
    blocked_id  uuid not null references fans.member (member_id) on delete cascade,
    created_at  timestamptz not null,
    primary key (member_id, blocked_id),
    constraint fan_block_other check (member_id <> blocked_id)
);

-- What a fan's page shows. No row: the page is open and can be followed, and shows nothing beyond name, photo and live posts.
create table if not exists fans.fan_page (
    member_id       uuid primary key references fans.member (member_id) on delete cascade,
    is_open         boolean not null default true,
    can_follow      boolean not null default true,
    show_culture    boolean not null default false,
    show_genres     boolean not null default false,
    show_artists    boolean not null default false,
    show_playlists  boolean not null default false,
    updated_at      timestamptz not null
);

-- reply: on my thread; also: in a thread I replied to; playlist: a comment on my playlist; reaction: one row per thread or
-- playlist, whoever reacts; follow: a new follower; thread: someone I follow started one; trusted: my replies appear at once.
create table if not exists fans.notification (
    notification_id  bigint generated always as identity primary key,
    member_id        uuid not null references fans.member (member_id) on delete cascade,
    kind             text not null,
    actor_id         uuid references fans.member (member_id) on delete cascade,
    target_type      text,
    target_id        bigint,
    comment_id       bigint references fans.comment (comment_id) on delete cascade,
    created_at       timestamptz not null,
    seen_at          timestamptz,
    constraint notification_kind check (kind in ('reply', 'also', 'playlist', 'reaction', 'follow', 'thread', 'trusted')),
    constraint notification_target check (target_type in ('thread', 'playlist')),
    constraint notification_parts check (
        (kind = 'trusted') = (actor_id is null)
        and (kind in ('reply', 'also', 'playlist')) = (comment_id is not null)
        and (kind in ('follow', 'trusted')) = (target_id is null)
        and (target_id is null) = (target_type is null))
);
create index if not exists notification_member on fans.notification (member_id, created_at desc);
create index if not exists notification_actor on fans.notification (actor_id);
-- Nothing is told twice, for example when a post is taken down and put back.
create unique index if not exists notification_comment on fans.notification (comment_id, member_id) where comment_id is not null;
create unique index if not exists notification_target_once on fans.notification (member_id, kind, target_type, target_id)
    where kind in ('reaction', 'thread');
create unique index if not exists notification_follow_once on fans.notification (member_id, actor_id) where kind = 'follow';
create unique index if not exists notification_trusted_once on fans.notification (member_id) where kind = 'trusted';

-- A fan's report about a comment, a thread or another fan.
create table if not exists fans.fan_report (
    report_id    bigint generated always as identity primary key,
    reporter_id  uuid not null references fans.member (member_id) on delete cascade,
    comment_id   bigint references fans.comment (comment_id) on delete cascade,
    thread_id    bigint references fans.thread (thread_id) on delete cascade,
    fan_id       uuid references fans.member (member_id) on delete cascade,
    reason       text not null,
    created_at   timestamptz not null,
    handled_at   timestamptz,
    constraint fan_report_about check (num_nonnulls(comment_id, thread_id, fan_id) = 1),
    constraint fan_report_reason check (reason in ('insult', 'spam', 'scam', 'private', 'other'))
);
create unique index if not exists fan_report_comment on fans.fan_report (comment_id, reporter_id) where comment_id is not null;
create unique index if not exists fan_report_thread on fans.fan_report (thread_id, reporter_id) where thread_id is not null;
create unique index if not exists fan_report_fan on fans.fan_report (fan_id, reporter_id) where fan_id is not null and handled_at is null;
create index if not exists fan_report_reporter on fans.fan_report (reporter_id);

alter table fans.fan_follow   enable row level security;
alter table fans.fan_block    enable row level security;
alter table fans.fan_page     enable row level security;
alter table fans.notification enable row level security;
alter table fans.fan_report   enable row level security;
revoke all on fans.fan_follow, fans.fan_block, fans.fan_page, fans.notification, fans.fan_report from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        revoke all on fans.fan_follow, fans.fan_block, fans.fan_page, fans.notification, fans.fan_report from anon, authenticated;
    end if;
end $$;

-- Replies that went live without waiting, and when the team read them.
alter table fans.comment add column if not exists auto_live_at timestamptz;
alter table fans.comment add column if not exists checked_at timestamptz;
create index if not exists comment_to_check on fans.comment (comment_id) where auto_live_at is not null and checked_at is null;

-- Do this fan's replies wait? auto: they stop waiting once the fan has earned it; always; never.
alter table fans.member add column if not exists trust_mode text not null default 'auto';
alter table fans.member drop constraint if exists member_trust_mode;
alter table fans.member add constraint member_trust_mode check (trust_mode in ('auto', 'always', 'never'));
alter table fans.member add column if not exists trusted_since timestamptz;

alter table fans.email_pref add column if not exists replies boolean not null default false;
alter table fans.email_pref add column if not exists replies_checked_at timestamptz;
alter table fans.email_pref add column if not exists replies_since timestamptz;
-- When the fan answered the question under their first posts, yes or no: nobody is asked twice.
alter table fans.email_pref add column if not exists replies_answered_at timestamptz;
alter table fans.email_consent drop constraint if exists email_consent_list_check;
alter table fans.email_consent add constraint email_consent_list_check check (list in ('alerts', 'weekly', 'replies'));
alter table fans.email_sent drop constraint if exists email_sent_list_check;
alter table fans.email_sent add constraint email_sent_list_check check (list in ('alerts', 'weekly', 'replies'));

-- ---- Trust -------------------------------------------------------------------------------------------------

-- Three approved posts, and nothing refused and no warning, pause or suspension in the last 90 days. A reply that went live
-- by itself counts only once the team has read it.
create or replace function fans.approved_posts(p_member_id uuid)
returns integer language sql stable security definer set search_path = '' as $$
    select ((select count(*) from fans.comment c where c.member_id = p_member_id and c.status = 'active'
               and (c.auto_live_at is null or c.checked_at is not null or c.moderated_at is not null))
          + (select count(*) from fans.thread t where t.member_id = p_member_id and t.status = 'active'))::integer
$$;

create or replace function fans.has_earned_trust(p_member_id uuid, p_now timestamptz)
returns boolean language sql stable security definer set search_path = '' as $$
    select fans.approved_posts(p_member_id) >= 3
       and not exists (select from fans.comment c where c.member_id = p_member_id and c.status = 'inactive' and c.refused_at > p_now - interval '90 days')
       and not exists (select from fans.thread t where t.member_id = p_member_id and t.status = 'inactive' and t.refused_at > p_now - interval '90 days')
       and not exists (select from fans.member_action a where a.member_id = p_member_id and a.action <> 'restore'
                         and a.created_at > p_now - interval '90 days')
$$;

-- Keeps the date a fan became trusted, and tells them the first time.
create or replace function fans.trust_refresh(p_member_id uuid, p_now timestamptz)
returns void language plpgsql security definer set search_path = '' as $$
declare v_mode text; v_since timestamptz;
begin
    select m.trust_mode, m.trusted_since into v_mode, v_since from fans.member m where m.member_id = p_member_id;
    if fans.has_earned_trust(p_member_id, p_now) then
        if v_since is not null then return; end if;
        update fans.member m set trusted_since = p_now where m.member_id = p_member_id;
        if v_mode = 'auto' then
            insert into fans.notification (member_id, kind, created_at) values (p_member_id, 'trusted', p_now)
            on conflict do nothing;
        end if;
    elsif v_since is not null then
        update fans.member m set trusted_since = null where m.member_id = p_member_id;
    end if;
end $$;

-- ---- Who is told what (triggers, so that every way to approve a post tells the same people) -----------------

create or replace function fans.fan_block_between(p_a uuid, p_b uuid)
returns boolean language sql stable security definer set search_path = '' as $$
    select exists (select from fans.fan_block b where (b.member_id = p_a and b.blocked_id = p_b) or (b.member_id = p_b and b.blocked_id = p_a))
$$;

create or replace function fans.fn_comment_changed()
returns trigger language plpgsql security definer set search_path = '' as $$
declare v_owner uuid;
begin
    if tg_op = 'UPDATE' and new.moderated_at is distinct from old.moderated_at then
        update fans.fan_report r set handled_at = new.moderated_at where r.comment_id = new.comment_id and r.handled_at is null;
    end if;
    if new.status = 'active' and (tg_op = 'INSERT' or old.status <> 'active') then
        if new.target_type = 'thread' then
            select t.member_id into v_owner from fans.thread t where t.thread_id = new.target_id;
        elsif new.target_type = 'playlist' then
            select p.member_id into v_owner from fans.playlist p where p.playlist_id = new.target_id;
        end if;
        insert into fans.notification (member_id, kind, actor_id, target_type, target_id, comment_id, created_at)
        select x.id, x.kind, new.member_id, new.target_type, new.target_id, new.comment_id, new.updated_at
        from (select v_owner as id, case new.target_type when 'thread' then 'reply' else 'playlist' end as kind where v_owner is not null
              union all
              select distinct c.member_id, 'also' from fans.comment c
              where new.target_type = 'thread' and c.target_type = 'thread' and c.target_id = new.target_id
                and c.status = 'active' and c.member_id is distinct from v_owner) x
        where x.id <> new.member_id and not fans.fan_block_between(x.id, new.member_id)
        on conflict do nothing;
    end if;
    if tg_op = 'UPDATE' then perform fans.trust_refresh(new.member_id, new.updated_at); end if;
    return null;
end $$;

create or replace function fans.fn_thread_changed()
returns trigger language plpgsql security definer set search_path = '' as $$
begin
    if new.moderated_at is distinct from old.moderated_at then
        update fans.fan_report r set handled_at = new.moderated_at where r.thread_id = new.thread_id and r.handled_at is null;
    end if;
    if new.status = 'active' and old.status <> 'active' then
        insert into fans.notification (member_id, kind, actor_id, target_type, target_id, created_at)
        select f.follower_id, 'thread', new.member_id, 'thread', new.thread_id, new.updated_at
        from fans.fan_follow f
        left join fans.fan_page p on p.member_id = f.fan_id
        where f.fan_id = new.member_id and coalesce(p.is_open and p.can_follow, true)
          and not fans.fan_block_between(f.follower_id, new.member_id)
        on conflict do nothing;
    end if;
    perform fans.trust_refresh(new.member_id, new.updated_at);
    return null;
end $$;

-- One line for everyone who reacts to the same thing. It counts as new again when someone else reacts.
create or replace function fans.fn_reaction_added()
returns trigger language plpgsql security definer set search_path = '' as $$
begin
    insert into fans.notification as n (member_id, kind, actor_id, target_type, target_id, created_at)
    select x.id, 'reaction', new.member_id, new.target_type, new.target_id, new.created_at
    from (select t.member_id as id from fans.thread t where new.target_type = 'thread' and t.thread_id = new.target_id
          union all
          select p.member_id from fans.playlist p where new.target_type = 'playlist' and p.playlist_id = new.target_id) x
    where x.id <> new.member_id and not fans.fan_block_between(x.id, new.member_id)
    on conflict (member_id, kind, target_type, target_id) where kind in ('reaction', 'thread')
    do update set actor_id = excluded.actor_id, created_at = excluded.created_at, seen_at = null
    where n.actor_id <> excluded.actor_id;
    return null;
end $$;

create or replace function fans.fn_member_action_added()
returns trigger language plpgsql security definer set search_path = '' as $$
begin
    perform fans.trust_refresh(new.member_id, new.created_at);
    return null;
end $$;

create or replace trigger comment_changed after insert or update of status, refused_at, moderated_at on fans.comment
    for each row execute function fans.fn_comment_changed();
create or replace trigger thread_changed after update of status, refused_at, moderated_at on fans.thread
    for each row execute function fans.fn_thread_changed();
create or replace trigger reaction_added after insert on fans.reaction
    for each row execute function fans.fn_reaction_added();
create or replace trigger member_action_added after insert on fans.member_action
    for each row execute function fans.fn_member_action_added();

-- ---- Posting -----------------------------------------------------------------------------------------------

-- Adds a comment. It goes live at once when the fan is trusted and p_plain says that it has no link, phone number or email
-- address; otherwise it waits, like with fn_public_social_comment_insert.
create or replace function fans.fn_public_social_comment_add(p_target_type text, p_target_id bigint, p_member_id uuid,
    p_body text, p_plain boolean, p_now timestamptz)
returns table (comment_id bigint, target_type text, target_id bigint, member_id uuid, author_name text, body text,
               status text, created_at timestamptz)
language sql volatile security definer set search_path = '' as $$
    with who as (
        select m.member_id, coalesce(m.display_name, 'Fan') as name,
               p_plain and case m.trust_mode when 'always' then false when 'never' then true
                                else fans.has_earned_trust(m.member_id, p_now) end as live
        from fans.member m where m.member_id = p_member_id
    ), c as (
        insert into fans.comment (target_type, target_id, member_id, body, status, created_at, updated_at, auto_live_at)
        select p_target_type, p_target_id, who.member_id, p_body, case when who.live then 'active' else 'inactive' end,
               p_now, p_now, case when who.live then p_now end
        from who
        returning *)
    select c.comment_id, c.target_type, c.target_id, c.member_id, who.name, c.body, c.status, c.created_at
    from c cross join who
$$;

-- ---- Notifications -----------------------------------------------------------------------------------------

-- What a fan can see under the bell: nothing about posts that were taken down, suspended fans or fans they blocked.
-- Lines older than 90 days are dropped. other_count: how many more fans reacted.
create or replace function fans.notification_rows(p_member_id uuid)
returns table (notification_id bigint, kind text, actor_id uuid, actor_name text, other_count integer, target_type text,
               target_id bigint, title text, quote text, comment_id bigint, created_at timestamptz, seen boolean)
language sql stable security definer set search_path = '' as $$
    select n.notification_id, n.kind, a.member_id, coalesce(a.display_name, 'Fan'), coalesce(r.n - 1, 0)::integer, n.target_type,
           n.target_id, coalesce(t.title, p.title), c.body, n.comment_id, n.created_at, n.seen_at is not null
    from fans.notification n
    left join lateral (
        select (array_agg(x.member_id order by x.at desc))[1] as latest, count(*) as n
        from (select q.member_id, max(q.created_at) as at from fans.reaction q
              join fans.member qm on qm.member_id = q.member_id and qm.status = 'active'
              where n.kind = 'reaction' and q.target_type = n.target_type and q.target_id = n.target_id and q.member_id <> n.member_id
                and not exists (select from fans.fan_block b where b.member_id = n.member_id and b.blocked_id = q.member_id)
              group by q.member_id) x) r on true
    left join fans.member a on a.member_id = case when n.kind = 'reaction' then r.latest else n.actor_id end and a.status = 'active'
    left join fans.thread t on n.target_type = 'thread' and t.thread_id = n.target_id and t.status = 'active'
    left join fans.playlist p on n.target_type = 'playlist' and p.playlist_id = n.target_id and p.visibility = 'link' and p.review <> 'hidden'
    left join fans.comment c on c.comment_id = n.comment_id and c.status = 'active'
    where n.member_id = p_member_id
      and (n.kind = 'trusted' or a.member_id is not null)
      and (n.comment_id is null or c.comment_id is not null)
      and (n.target_id is null or t.thread_id is not null or p.playlist_id is not null)
      and not exists (select from fans.fan_block b where b.member_id = n.member_id and b.blocked_id = a.member_id)
      and (n.kind <> 'follow' or exists (select from fans.fan_follow f where f.follower_id = n.actor_id and f.fan_id = n.member_id))
$$;

create or replace function fans.fn_public_notification_count(p_member_id uuid)
returns integer language sql stable security definer set search_path = '' as $$
    select case when exists (select from fans.notification n where n.member_id = p_member_id and n.seen_at is null)
           then (select count(*) from fans.notification_rows(p_member_id) r where not r.seen)::integer else 0 end
$$;

-- Whether one fan may follow another: an open page that takes followers, and nobody blocked the other.
create or replace function fans.can_follow_fan(p_member_id uuid, p_fan_id uuid)
returns boolean language sql stable security definer set search_path = '' as $$
    select p_member_id <> p_fan_id and not fans.fan_block_between(p_member_id, p_fan_id) and exists (
        select from fans.member m left join fans.fan_page p on p.member_id = m.member_id
        where m.member_id = p_fan_id and m.status = 'active' and coalesce(p.is_open and p.can_follow, true))
$$;

-- Latest first. can_follow_back: a new follower the fan doesn't follow yet and may. With p_since, only what came after it
-- and was not seen yet, for the email.
create or replace function fans.fn_public_notification_list(p_member_id uuid, p_since timestamptz, p_limit integer)
returns table (notification_id bigint, kind text, actor_id uuid, actor_name text, other_count integer, target_type text,
               target_id bigint, title text, quote text, comment_id bigint, created_at timestamptz, seen boolean, can_follow_back boolean)
language sql stable security definer set search_path = '' as $$
    select r.*, r.kind = 'follow' and fans.can_follow_fan(p_member_id, r.actor_id)
                and not exists (select from fans.fan_follow f where f.follower_id = p_member_id and f.fan_id = r.actor_id)
    from fans.notification_rows(p_member_id) r
    where p_since is null or (not r.seen and r.created_at > p_since)
    order by r.created_at desc, r.notification_id desc
    limit p_limit
$$;

-- Marks lines as seen: one (p_id), those about one thread or playlist, or all when everything is null.
create or replace function fans.fn_public_notification_seen(p_member_id uuid, p_id bigint, p_target_type text, p_target_id bigint,
    p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    delete from fans.notification n where n.member_id = p_member_id and n.created_at < p_now - interval '90 days';
    update fans.notification n set seen_at = p_now
    where n.member_id = p_member_id and n.seen_at is null
      and (p_id is null or n.notification_id = p_id)
      and (p_target_type is null or (n.target_type = p_target_type and n.target_id = p_target_id));
$$;

-- ---- Fan pages ---------------------------------------------------------------------------------------------

-- A fan's page as p_viewer finds it. No row for a fan who isn't active, or whose page is closed to everyone but them.
create or replace function fans.fn_public_fan_page_get(p_member_id uuid, p_viewer uuid)
returns table (member_id uuid, display_name text, site_id integer, joined_at timestamptz, genres text[], followers integer,
               follows integer, is_open boolean, can_follow boolean, show_culture boolean, show_genres boolean, show_artists boolean,
               show_playlists boolean, is_following boolean, is_blocked boolean, may_follow boolean)
language sql stable security definer set search_path = '' as $$
    select m.member_id, coalesce(m.display_name, 'Fan'), m.site_id, m.created_at, coalesce(m.genres, '{}'),
           (select count(*) from fans.fan_follow f join fans.member o on o.member_id = f.follower_id and o.status = 'active'
            where f.fan_id = m.member_id)::integer,
           (select count(*) from fans.fan_follow f join fans.member o on o.member_id = f.fan_id and o.status = 'active'
            where f.follower_id = m.member_id)::integer,
           coalesce(p.is_open, true), coalesce(p.can_follow, true), coalesce(p.show_culture, false), coalesce(p.show_genres, false),
           coalesce(p.show_artists, false), coalesce(p.show_playlists, false),
           exists (select from fans.fan_follow f where f.follower_id = p_viewer and f.fan_id = m.member_id),
           exists (select from fans.fan_block b where b.member_id = p_viewer and b.blocked_id = m.member_id),
           case when p_viewer is null then coalesce(p.can_follow, true) else fans.can_follow_fan(p_viewer, m.member_id) end
    from fans.member m left join fans.fan_page p on p.member_id = m.member_id
    where m.member_id = p_member_id and m.status = 'active' and (coalesce(p.is_open, true) or m.member_id = p_viewer)
$$;

create or replace function fans.fn_public_fan_page_save(p_member_id uuid, p_is_open boolean, p_can_follow boolean,
    p_show_culture boolean, p_show_genres boolean, p_show_artists boolean, p_show_playlists boolean, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    insert into fans.fan_page (member_id, is_open, can_follow, show_culture, show_genres, show_artists, show_playlists, updated_at)
    values (p_member_id, p_is_open, p_can_follow, p_show_culture, p_show_genres, p_show_artists, p_show_playlists, p_now)
    on conflict (member_id) do update set is_open = excluded.is_open, can_follow = excluded.can_follow,
        show_culture = excluded.show_culture, show_genres = excluded.show_genres, show_artists = excluded.show_artists,
        show_playlists = excluded.show_playlists, updated_at = excluded.updated_at
$$;

-- Which of these fans have a page that others can open, so their names can link to it.
create or replace function fans.fn_public_fan_page_open_list(p_member_ids uuid[])
returns table (member_id uuid) language sql stable security definer set search_path = '' as $$
    select m.member_id from fans.member m left join fans.fan_page p on p.member_id = m.member_id
    where m.member_id = any (p_member_ids) and m.status = 'active' and coalesce(p.is_open, true)
$$;

-- The fan's live threads and their live replies to live threads, latest first. comment_id is null for a thread.
create or replace function fans.fn_public_fan_page_post_list(p_member_id uuid, p_limit integer)
returns table (thread_id bigint, comment_id bigint, title text, body text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select x.* from (
        select t.thread_id, null::bigint as comment_id, t.title, t.body, t.created_at
        from fans.thread t where t.member_id = p_member_id and t.status = 'active'
        union all
        select t.thread_id, c.comment_id, t.title, c.body, c.created_at
        from fans.comment c join fans.thread t on t.thread_id = c.target_id and t.status = 'active'
        where c.member_id = p_member_id and c.target_type = 'thread' and c.status = 'active') x
    order by x.created_at desc, x.comment_id desc nulls last
    limit p_limit
$$;

-- ---- Following, blocking, reporting ------------------------------------------------------------------------

-- False when the fan can't be followed, or the follower isn't active.
create or replace function fans.fn_public_fan_follow_set(p_member_id uuid, p_fan_id uuid, p_follow boolean, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if not p_follow then
        delete from fans.fan_follow f where f.follower_id = p_member_id and f.fan_id = p_fan_id;
        return true;
    end if;
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active')
       or not fans.can_follow_fan(p_member_id, p_fan_id) then return false; end if;
    insert into fans.fan_follow (follower_id, fan_id, created_at) values (p_member_id, p_fan_id, p_now) on conflict do nothing;
    insert into fans.notification (member_id, kind, actor_id, created_at) values (p_fan_id, 'follow', p_member_id, p_now)
    on conflict do nothing;
    return true;
end $$;

-- Blocking also ends following, both ways. Unblocking doesn't bring it back.
create or replace function fans.fn_public_fan_block_set(p_member_id uuid, p_fan_id uuid, p_block boolean, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if not p_block then
        delete from fans.fan_block b where b.member_id = p_member_id and b.blocked_id = p_fan_id;
        return true;
    end if;
    if p_member_id = p_fan_id or not exists (select from fans.member m where m.member_id = p_fan_id) then return false; end if;
    insert into fans.fan_block (member_id, blocked_id, created_at) values (p_member_id, p_fan_id, p_now) on conflict do nothing;
    delete from fans.fan_follow f where (f.follower_id = p_member_id and f.fan_id = p_fan_id) or (f.follower_id = p_fan_id and f.fan_id = p_member_id);
    return true;
end $$;

create or replace function fans.fn_public_fan_block_list(p_member_id uuid)
returns table (member_id uuid, display_name text) language sql stable security definer set search_path = '' as $$
    select b.blocked_id, coalesce(m.display_name, 'Fan') from fans.fan_block b join fans.member m on m.member_id = b.blocked_id
    where b.member_id = p_member_id order by b.created_at desc
$$;

-- p_kind: comment or thread (p_item_id), or fan (p_fan_id). Returns the author's id and name so the page can offer to block
-- them; no row when there is nothing live to report, or it is the fan's own. Reporting the same thing again changes nothing.
create or replace function fans.fn_public_fan_report_about(p_member_id uuid, p_kind text, p_item_id bigint, p_fan_id uuid)
returns table (fan_id uuid, display_name text, body text) language sql stable security definer set search_path = '' as $$
    select m.member_id, coalesce(m.display_name, 'Fan'), x.body
    from (select c.member_id as id, c.body from fans.comment c where p_kind = 'comment' and c.comment_id = p_item_id and c.status = 'active'
          union all
          select t.member_id, t.title from fans.thread t where p_kind = 'thread' and t.thread_id = p_item_id and t.status = 'active'
          union all
          select p_fan_id, null where p_kind = 'fan') x
    join fans.member m on m.member_id = x.id and m.status = 'active'
    where x.id <> p_member_id
$$;

create or replace function fans.fn_public_fan_report_add(p_member_id uuid, p_kind text, p_item_id bigint, p_fan_id uuid,
    p_reason text, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
begin
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active')
       or not exists (select from fans.fn_public_fan_report_about(p_member_id, p_kind, p_item_id, p_fan_id)) then return false; end if;
    insert into fans.fan_report (reporter_id, comment_id, thread_id, fan_id, reason, created_at)
    values (p_member_id, case p_kind when 'comment' then p_item_id end, case p_kind when 'thread' then p_item_id end,
            case p_kind when 'fan' then p_fan_id end, p_reason, p_now)
    on conflict do nothing;
    return true;
end $$;

-- For the fan's data download. It doesn't say who reported or blocked them.
create or replace function fans.fn_public_fan_connection_export(p_member_id uuid)
returns jsonb language sql stable security definer set search_path = '' as $$
    select jsonb_build_object(
        'page', (select to_jsonb(p) - 'member_id' from fans.fan_page p where p.member_id = p_member_id),
        'replies_wait_for_approval', (select m.trust_mode from fans.member m where m.member_id = p_member_id),
        'fans_followed', (select coalesce(jsonb_agg(jsonb_build_object('name', m.display_name, 'since', f.created_at) order by f.created_at), '[]')
                          from fans.fan_follow f join fans.member m on m.member_id = f.fan_id where f.follower_id = p_member_id),
        'followers', (select coalesce(jsonb_agg(jsonb_build_object('name', m.display_name, 'since', f.created_at) order by f.created_at), '[]')
                      from fans.fan_follow f join fans.member m on m.member_id = f.follower_id where f.fan_id = p_member_id),
        'fans_blocked', (select coalesce(jsonb_agg(jsonb_build_object('name', m.display_name, 'since', b.created_at) order by b.created_at), '[]')
                         from fans.fan_block b join fans.member m on m.member_id = b.blocked_id where b.member_id = p_member_id),
        'reports_made', (select coalesce(jsonb_agg(jsonb_build_object('comment_id', r.comment_id, 'thread_id', r.thread_id, 'fan', m.display_name,
                                                                     'reason', r.reason, 'at', r.created_at) order by r.report_id), '[]')
                         from fans.fan_report r left join fans.member m on m.member_id = r.fan_id where r.reporter_id = p_member_id),
        'notifications', (select coalesce(jsonb_agg(jsonb_build_object('kind', n.kind, 'from', n.actor_name, 'about', n.title, 'at', n.created_at,
                                                                      'seen', n.seen) order by n.created_at), '[]')
                          from fans.notification_rows(p_member_id) n))
$$;

-- ---- The team: "To check" ----------------------------------------------------------------------------------

-- An admin with the Community section, or a fan who moderates the site.
create or replace function fans.can_check_posts(p_actor_id uuid)
returns boolean language sql stable security definer set search_path = '' as $$
    select fans.fn_public_admin_can(p_actor_id, 'community')
        or exists (select from fans.member m where m.member_id = p_actor_id and m.status = 'active' and m.role in ('moderator', 'admin'))
$$;

-- Live replies nobody on the team has read yet, and everything that was reported: the most reported first, then the latest.
-- The same columns as the moderation list (title: the thread, for a reply too), and how many fans reported it with their different reasons. kind 'fan' is a report
-- about the fan: item_id is 0 and member_id says who.
create or replace function fans.check_rows()
returns table (kind text, item_id bigint, target_type text, target_id bigint, author_name text, author_email text, title text, body text,
               status text, created_at timestamptz, member_id uuid, reports integer, reasons text[])
language sql stable security definer set search_path = '' as $$
    select x.kind, x.item_id, x.target_type, x.target_id, coalesce(m.display_name, 'Fan'), m.email, x.title, x.body, 'active',
           x.created_at, x.member_id, x.reports, x.reasons
    from (select 'comment'::text, c.comment_id, c.target_type, c.target_id, c.member_id, q.title, c.body, c.created_at,
                 r.n, r.reasons
          from fans.comment c
          left join fans.thread q on c.target_type = 'thread' and q.thread_id = c.target_id
          left join lateral (select count(*)::integer as n, array_agg(distinct r.reason) as reasons from fans.fan_report r
                             where r.comment_id = c.comment_id and r.handled_at is null) r on true
          where c.status = 'active' and (r.n > 0 or (c.auto_live_at is not null and c.checked_at is null and c.moderated_at is null))
          union all
          select 'thread', t.thread_id, 'thread', t.thread_id, t.member_id, t.title, t.body, t.created_at, r.n, r.reasons
          from fans.thread t
          join (select r.thread_id, count(*)::integer as n, array_agg(distinct r.reason) as reasons from fans.fan_report r
                where r.handled_at is null and r.thread_id is not null group by r.thread_id) r on r.thread_id = t.thread_id
          where t.status = 'active'
          union all
          select 'fan', 0, 'fan', 0, r.fan_id, null, '', max(r.created_at), count(*)::integer, array_agg(distinct r.reason)
          from fans.fan_report r join fans.member f on f.member_id = r.fan_id and f.status = 'active'
          where r.handled_at is null and r.fan_id is not null group by r.fan_id
         ) x (kind, item_id, target_type, target_id, member_id, title, body, created_at, reports, reasons)
    join fans.member m on m.member_id = x.member_id
$$;

create or replace function fans.fn_public_social_check_list(p_actor_id uuid, p_limit integer)
returns table (kind text, item_id bigint, target_type text, target_id bigint, author_name text, author_email text, title text, body text,
               status text, created_at timestamptz, member_id uuid, reports integer, reasons text[])
language sql stable security definer set search_path = '' as $$
    select r.* from fans.check_rows() r where fans.can_check_posts(p_actor_id)
    order by r.reports desc, r.created_at desc, r.item_id desc limit p_limit
$$;

create or replace function fans.fn_public_social_check_count(p_actor_id uuid)
returns integer language sql stable security definer set search_path = '' as $$
    select case when fans.can_check_posts(p_actor_id) then (select count(*) from fans.check_rows())::integer else 0 end
$$;

-- The team read it and it stays: ok, not_allowed or not_found.
create or replace function fans.fn_public_social_check_done(p_actor_id uuid, p_kind text, p_item_id bigint, p_fan_id uuid, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare n integer; m integer := 0;
begin
    if not fans.can_check_posts(p_actor_id) then return 'not_allowed'; end if;
    update fans.fan_report r set handled_at = p_now
    where r.handled_at is null and case p_kind when 'comment' then r.comment_id = p_item_id when 'thread' then r.thread_id = p_item_id
                                               when 'fan' then r.fan_id = p_fan_id else false end;
    get diagnostics n = row_count;
    if p_kind = 'comment' then
        update fans.comment c set checked_at = p_now where c.comment_id = p_item_id and c.auto_live_at is not null and c.checked_at is null;
        get diagnostics m = row_count;
        -- This may be the third approved post of a fan an admin chose never to hold back.
        perform fans.trust_refresh(c.member_id, p_now) from fans.comment c where c.comment_id = p_item_id and m = 1;
    end if;
    return case when n + m > 0 then 'ok' else 'not_found' end;
end $$;

-- Whether a fan's replies wait, for their page in the admin. trusted: what happens now. No row without the Community section.
create or replace function fans.fn_public_admin_fan_trust_get(p_actor_id uuid, p_member_id uuid, p_now timestamptz)
returns table (mode text, earned boolean, trusted_since timestamptz, approved integer, followers integer)
language sql stable security definer set search_path = '' as $$
    select m.trust_mode, fans.has_earned_trust(m.member_id, p_now), m.trusted_since, fans.approved_posts(m.member_id),
           (select count(*) from fans.fan_follow f where f.fan_id = m.member_id)::integer
    from fans.member m where m.member_id = p_member_id and fans.fn_public_admin_can(p_actor_id, 'community')
$$;

-- ok, not_allowed, invalid or not_found.
create or replace function fans.fn_public_admin_fan_trust_set(p_actor_id uuid, p_member_id uuid, p_mode text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_can(p_actor_id, 'community') then return 'not_allowed'; end if;
    if p_mode is null or p_mode not in ('auto', 'always', 'never') then return 'invalid'; end if;
    update fans.member m set trust_mode = p_mode, updated_at = p_now where m.member_id = p_member_id;
    return case when found then 'ok' else 'not_found' end;
end $$;

-- ---- The third email: someone replied to you ----------------------------------------------------------------
-- The functions of 029_alerts.sql, with 'replies' added. It goes out between 9 am and 9 pm where the fan lives, at most once a
-- day, and only when a reply of the last 7 days is still unread after 10 minutes.

drop function if exists fans.fn_public_email_pref_get(uuid);
drop function if exists fans.fn_public_email_pref_by_key(uuid);
drop function if exists fans.fn_public_email_setting_get(timestamptz);

create or replace function fans.fn_public_email_pref_get(p_member_id uuid)
returns table (alerts boolean, weekly boolean, replies boolean, replies_answered boolean)
language sql stable security definer set search_path = '' as $$
    select p.alerts, p.weekly, p.replies, p.replies_answered_at is not null from fans.email_pref p where p.member_id = p_member_id
$$;

create or replace function fans.fn_public_email_pref_set(p_member_id uuid, p_list text, p_on boolean, p_wording text,
    p_source text, p_ip inet, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare v_pref fans.email_pref;
begin
    if p_list not in ('alerts', 'weekly', 'replies')
       or not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then
        return false;
    end if;
    insert into fans.email_pref (member_id) values (p_member_id) on conflict do nothing;
    select * into v_pref from fans.email_pref p where p.member_id = p_member_id for update;
    if p_list = 'replies' then
        update fans.email_pref p set replies_answered_at = p_now where p.member_id = p_member_id;
    end if;
    if p_on = (case p_list when 'alerts' then v_pref.alerts when 'weekly' then v_pref.weekly else v_pref.replies end) then return true; end if;
    if p_list = 'alerts' then
        -- From now on: nothing older is ever sent.
        update fans.email_pref p set alerts = p_on, alerts_checked_at = p_now where p.member_id = p_member_id;
    elsif p_list = 'replies' then
        update fans.email_pref p set replies = p_on, replies_checked_at = null, replies_since = p_now where p.member_id = p_member_id;
    else
        update fans.email_pref p set weekly = p_on where p.member_id = p_member_id;
    end if;
    insert into fans.email_consent (member_id, list, agreed, wording, source, ip, created_at)
    values (p_member_id, p_list, p_on, p_wording, p_source, p_ip, p_now);
    return true;
end $$;

create or replace function fans.fn_public_email_pref_by_key(p_key uuid)
returns table (alerts boolean, weekly boolean, replies boolean, replies_answered boolean)
language sql stable security definer set search_path = '' as $$
    select p.alerts, p.weekly, p.replies, p.replies_answered_at is not null from fans.email_pref p where p.email_key = p_key
$$;

create or replace function fans.fn_public_email_unsubscribe(p_key uuid, p_list text, p_ip inet, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare v_pref fans.email_pref;
begin
    select * into v_pref from fans.email_pref p where p.email_key = p_key for update;
    if not found then return false; end if;
    insert into fans.email_consent (member_id, list, agreed, source, ip, created_at)
    select v_pref.member_id, l.list, false, 'unsubscribe-link', p_ip, p_now
    from (values ('alerts', v_pref.alerts), ('weekly', v_pref.weekly), ('replies', v_pref.replies)) l (list, is_on)
    where l.is_on and p_list in (l.list, 'all');
    update fans.email_pref p set alerts = p.alerts and p_list not in ('alerts', 'all'),
                                 weekly = p.weekly and p_list not in ('weekly', 'all'),
                                 replies = p.replies and p_list not in ('replies', 'all')
    where p.member_id = v_pref.member_id;
    return true;
end $$;

create or replace function fans.fn_public_email_pref_export(p_member_id uuid)
returns text language sql stable security definer set search_path = '' as $$
    select jsonb_build_object(
        'cultures_followed', (select coalesce(jsonb_agg(jsonb_build_object('culture', c.site_name, 'since', c.followed_at)), '[]')
                              from fans.fn_public_follow_culture_mine(p_member_id) c),
        'alerts', coalesce((select p.alerts from fans.email_pref p where p.member_id = p_member_id), false),
        'weekly_email', coalesce((select p.weekly from fans.email_pref p where p.member_id = p_member_id), false),
        'replies_email', coalesce((select p.replies from fans.email_pref p where p.member_id = p_member_id), false),
        'choices', (select coalesce(jsonb_agg(jsonb_build_object('email', c.list, 'agreed', c.agreed, 'wording', c.wording,
                                                                'where', c.source, 'ip', host(c.ip), 'at', c.created_at) order by c.consent_id), '[]')
                    from fans.email_consent c where c.member_id = p_member_id))::text
$$;

create or replace function fans.fn_public_email_claim(p_list text, p_now timestamptz)
returns table (member_id uuid, email text, lang text, email_key uuid, since timestamptz, checked_before timestamptz)
language plpgsql security definer set search_path = '' as $$
declare v_set fans.email_setting; v_due record;
begin
    select * into v_set from fans.email_setting;
    if not coalesce(v_set.enabled, false) or p_list not in ('alerts', 'weekly', 'replies')
       or (select count(*) from fans.email_sent s where s.sent_at >= date_trunc('day', p_now at time zone 'utc') at time zone 'utc') >= v_set.daily_cap then
        return;
    end if;
    select p.member_id as id, m.email::text as address, m.lang::text as speaks, p.email_key as key,
           case p_list when 'alerts' then p.alerts_checked_at when 'weekly' then p.weekly_checked_at else p.replies_checked_at end as before,
           p.replies_since
    into v_due
    from fans.email_pref p
    join fans.member m on m.member_id = p.member_id and m.status = 'active'
    cross join lateral (select coalesce(m.time_zone, 'America/New_York') as tz) z
    cross join lateral (select p_now at time zone z.tz as at) here
    where extract(hour from here.at) between 9 and 20
      and case p_list
          when 'alerts' then p.alerts and (p.alerts_checked_at is null or (p.alerts_checked_at at time zone z.tz)::date < here.at::date)
          when 'replies' then p.replies
               and (p.replies_checked_at is null or (p.replies_checked_at at time zone z.tz)::date < here.at::date)
               and exists (select from fans.notification_rows(p.member_id) n
                           where n.kind in ('reply', 'also', 'playlist') and not n.seen and n.created_at <= p_now - interval '10 minutes'
                             and n.created_at > greatest(coalesce(p.replies_checked_at, p.replies_since), p_now - interval '7 days'))
          else p.weekly and extract(isodow from here.at) >= 5
               and (p.weekly_checked_at is null or p.weekly_checked_at < p_now - interval '4 days') end
    order by 5 nulls first, p.member_id
    limit 1
    for update of p skip locked;
    if not found then return; end if;
    if p_list = 'alerts' then
        update fans.email_pref p set alerts_checked_at = p_now where p.member_id = v_due.id;
    elsif p_list = 'replies' then
        update fans.email_pref p set replies_checked_at = p_now where p.member_id = v_due.id;
    else
        update fans.email_pref p set weekly_checked_at = p_now where p.member_id = v_due.id;
    end if;
    -- After a pause (emails switched off, site down) only the last days count, not the whole backlog.
    return query select v_due.id, v_due.address, v_due.speaks, v_due.key,
        case p_list when 'alerts' then greatest(coalesce(v_due.before, p_now - interval '1 day'), p_now - interval '3 days')
                    when 'replies' then greatest(coalesce(v_due.before, v_due.replies_since), p_now - interval '7 days')
                    else p_now - interval '7 days' end, v_due.before;
end $$;

create or replace function fans.fn_public_email_release(p_list text, p_member_id uuid, p_checked_before timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.email_pref p set
        alerts_checked_at = case p_list when 'alerts' then p_checked_before else p.alerts_checked_at end,
        weekly_checked_at = case p_list when 'weekly' then p_checked_before else p.weekly_checked_at end,
        replies_checked_at = case p_list when 'replies' then p_checked_before else p.replies_checked_at end
    where p.member_id = p_member_id
$$;

create or replace function fans.fn_public_email_setting_get(p_now timestamptz)
returns table (enabled boolean, mailing_address text, daily_cap integer, last_run_at timestamptz, last_error text,
               last_error_at timestamptz, alerts_fans integer, weekly_fans integer, sent_today integer, sent_week integer, replies_fans integer)
language sql stable security definer set search_path = '' as $$
    select s.enabled, s.mailing_address, s.daily_cap, s.last_run_at, s.last_error, s.last_error_at,
           (select count(*) from fans.email_pref p join fans.member m using (member_id) where p.alerts and m.status = 'active')::integer,
           (select count(*) from fans.email_pref p join fans.member m using (member_id) where p.weekly and m.status = 'active')::integer,
           (select count(*) from fans.email_sent x where x.sent_at >= date_trunc('day', p_now at time zone 'utc') at time zone 'utc')::integer,
           (select count(*) from fans.email_sent x where x.sent_at > p_now - interval '7 days')::integer,
           (select count(*) from fans.email_pref p join fans.member m using (member_id) where p.replies and m.status = 'active')::integer
    from fans.email_setting s
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig, p.proname like 'fn\_public\_%' as callable
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('approved_posts', 'can_check_posts', 'can_follow_fan', 'check_rows', 'fan_block_between', 'fn_comment_changed',
            'fn_member_action_added', 'fn_reaction_added', 'fn_thread_changed', 'has_earned_trust', 'notification_rows',
            'trust_refresh', 'fn_public_admin_fan_trust_get', 'fn_public_admin_fan_trust_set', 'fn_public_fan_block_list',
            'fn_public_fan_block_set', 'fn_public_fan_connection_export', 'fn_public_fan_follow_set', 'fn_public_fan_page_get',
            'fn_public_fan_page_open_list', 'fn_public_fan_page_post_list', 'fn_public_fan_page_save',
            'fn_public_fan_report_about', 'fn_public_fan_report_add', 'fn_public_notification_count',
            'fn_public_notification_list', 'fn_public_notification_seen', 'fn_public_social_check_count',
            'fn_public_social_check_done', 'fn_public_social_check_list', 'fn_public_social_comment_add',
            'fn_public_email_pref_get', 'fn_public_email_pref_set', 'fn_public_email_pref_by_key', 'fn_public_email_unsubscribe',
            'fn_public_email_pref_export', 'fn_public_email_claim', 'fn_public_email_release', 'fn_public_email_setting_get')
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if f.callable and exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
end $$;

commit;
