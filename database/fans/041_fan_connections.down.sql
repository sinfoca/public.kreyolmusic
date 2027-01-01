-- Takes back 041_fan_connections.sql. Deploy the site's previous version first. Deletes who follows and blocked whom, page
-- choices, notifications and reports, and the fans' answers about the "someone replied to you" email.
begin;

drop trigger if exists comment_changed on fans.comment;
drop trigger if exists thread_changed on fans.thread;
drop trigger if exists reaction_added on fans.reaction;
drop trigger if exists member_action_added on fans.member_action;
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('approved_posts', 'can_check_posts', 'can_follow_fan', 'check_rows', 'fan_block_between', 'fn_comment_changed',
            'fn_member_action_added', 'fn_reaction_added', 'fn_thread_changed', 'has_earned_trust', 'notification_rows',
            'trust_refresh', 'fn_public_admin_fan_trust_get', 'fn_public_admin_fan_trust_set', 'fn_public_fan_block_list',
            'fn_public_fan_block_set', 'fn_public_fan_connection_export', 'fn_public_fan_follow_set', 'fn_public_fan_page_get',
            'fn_public_fan_page_open_list', 'fn_public_fan_page_post_list', 'fn_public_fan_page_save',
            'fn_public_fan_report_about', 'fn_public_fan_report_add', 'fn_public_notification_count',
            'fn_public_notification_list', 'fn_public_notification_seen', 'fn_public_social_check_count',
            'fn_public_social_check_done', 'fn_public_social_check_list', 'fn_public_social_comment_add')
    loop
        execute format('drop function %s', f.sig);
    end loop;
end $$;
drop table if exists fans.fan_report, fans.notification, fans.fan_page, fans.fan_block, fans.fan_follow;
alter table fans.comment drop column if exists auto_live_at, drop column if exists checked_at;
alter table fans.member drop column if exists trust_mode, drop column if exists trusted_since;
delete from fans.email_consent where list = 'replies';
delete from fans.email_sent where list = 'replies';
alter table fans.email_consent drop constraint if exists email_consent_list_check;
alter table fans.email_consent add constraint email_consent_list_check check (list in ('alerts', 'weekly'));
alter table fans.email_sent drop constraint if exists email_sent_list_check;
alter table fans.email_sent add constraint email_sent_list_check check (list in ('alerts', 'weekly'));
alter table fans.email_pref drop column if exists replies, drop column if exists replies_checked_at, drop column if exists replies_since,
    drop column if exists replies_answered_at;

-- The functions of 029_alerts.sql as they were.
drop function if exists fans.fn_public_email_pref_get(uuid);
drop function if exists fans.fn_public_email_pref_by_key(uuid);
drop function if exists fans.fn_public_email_setting_get(timestamptz);

create or replace function fans.fn_public_email_pref_get(p_member_id uuid)
returns table (alerts boolean, weekly boolean)
language sql stable security definer set search_path = '' as $$
    select p.alerts, p.weekly from fans.email_pref p where p.member_id = p_member_id
$$;

create or replace function fans.fn_public_email_pref_set(p_member_id uuid, p_list text, p_on boolean, p_wording text,
    p_source text, p_ip inet, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare v_pref fans.email_pref;
begin
    if p_list not in ('alerts', 'weekly')
       or not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then
        return false;
    end if;
    insert into fans.email_pref (member_id) values (p_member_id) on conflict do nothing;
    select * into v_pref from fans.email_pref p where p.member_id = p_member_id for update;
    if p_on = (case p_list when 'alerts' then v_pref.alerts else v_pref.weekly end) then return true; end if;
    if p_list = 'alerts' then
        -- From now on: nothing older is ever sent.
        update fans.email_pref p set alerts = p_on, alerts_checked_at = p_now where p.member_id = p_member_id;
    else
        update fans.email_pref p set weekly = p_on where p.member_id = p_member_id;
    end if;
    insert into fans.email_consent (member_id, list, agreed, wording, source, ip, created_at)
    values (p_member_id, p_list, p_on, p_wording, p_source, p_ip, p_now);
    return true;
end $$;

create or replace function fans.fn_public_email_pref_by_key(p_key uuid)
returns table (alerts boolean, weekly boolean)
language sql stable security definer set search_path = '' as $$
    select p.alerts, p.weekly from fans.email_pref p where p.email_key = p_key
$$;

create or replace function fans.fn_public_email_unsubscribe(p_key uuid, p_list text, p_ip inet, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare v_pref fans.email_pref;
begin
    select * into v_pref from fans.email_pref p where p.email_key = p_key for update;
    if not found then return false; end if;
    insert into fans.email_consent (member_id, list, agreed, source, ip, created_at)
    select v_pref.member_id, l.list, false, 'unsubscribe-link', p_ip, p_now
    from (values ('alerts', v_pref.alerts), ('weekly', v_pref.weekly)) l (list, is_on)
    where l.is_on and p_list in (l.list, 'all');
    update fans.email_pref p set alerts = p.alerts and p_list not in ('alerts', 'all'),
                                 weekly = p.weekly and p_list not in ('weekly', 'all')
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
    if not coalesce(v_set.enabled, false) or p_list not in ('alerts', 'weekly')
       or (select count(*) from fans.email_sent s where s.sent_at >= date_trunc('day', p_now at time zone 'utc') at time zone 'utc') >= v_set.daily_cap then
        return;
    end if;
    select p.member_id as id, m.email::text as address, m.lang::text as speaks, p.email_key as key,
           case p_list when 'alerts' then p.alerts_checked_at else p.weekly_checked_at end as before
    into v_due
    from fans.email_pref p
    join fans.member m on m.member_id = p.member_id and m.status = 'active'
    cross join lateral (select coalesce(m.time_zone, 'America/New_York') as tz) z
    cross join lateral (select p_now at time zone z.tz as at) here
    where extract(hour from here.at) between 9 and 20
      and case p_list
          when 'alerts' then p.alerts and (p.alerts_checked_at is null or (p.alerts_checked_at at time zone z.tz)::date < here.at::date)
          else p.weekly and extract(isodow from here.at) >= 5
               and (p.weekly_checked_at is null or p.weekly_checked_at < p_now - interval '4 days') end
    order by 5 nulls first, p.member_id
    limit 1
    for update of p skip locked;
    if not found then return; end if;
    if p_list = 'alerts' then
        update fans.email_pref p set alerts_checked_at = p_now where p.member_id = v_due.id;
    else
        update fans.email_pref p set weekly_checked_at = p_now where p.member_id = v_due.id;
    end if;
    -- After a pause (emails switched off, site down) only the last days count, not the whole backlog.
    return query select v_due.id, v_due.address, v_due.speaks, v_due.key,
        case p_list when 'alerts' then greatest(coalesce(v_due.before, p_now - interval '1 day'), p_now - interval '3 days')
                    else p_now - interval '7 days' end, v_due.before;
end $$;

create or replace function fans.fn_public_email_release(p_list text, p_member_id uuid, p_checked_before timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.email_pref p set
        alerts_checked_at = case p_list when 'alerts' then p_checked_before else p.alerts_checked_at end,
        weekly_checked_at = case p_list when 'weekly' then p_checked_before else p.weekly_checked_at end
    where p.member_id = p_member_id
$$;

create or replace function fans.fn_public_email_setting_get(p_now timestamptz)
returns table (enabled boolean, mailing_address text, daily_cap integer, last_run_at timestamptz, last_error text,
               last_error_at timestamptz, alerts_fans integer, weekly_fans integer, sent_today integer, sent_week integer)
language sql stable security definer set search_path = '' as $$
    select s.enabled, s.mailing_address, s.daily_cap, s.last_run_at, s.last_error, s.last_error_at,
           (select count(*) from fans.email_pref p join fans.member m using (member_id) where p.alerts and m.status = 'active')::integer,
           (select count(*) from fans.email_pref p join fans.member m using (member_id) where p.weekly and m.status = 'active')::integer,
           (select count(*) from fans.email_sent x where x.sent_at >= date_trunc('day', p_now at time zone 'utc') at time zone 'utc')::integer,
           (select count(*) from fans.email_sent x where x.sent_at > p_now - interval '7 days')::integer
    from fans.email_setting s
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig, p.proname like 'fn\_public\_%' as callable
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_email_pref_get', 'fn_public_email_pref_set', 'fn_public_email_pref_by_key', 'fn_public_email_unsubscribe',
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
