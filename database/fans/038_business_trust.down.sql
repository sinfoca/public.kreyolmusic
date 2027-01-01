-- Rollback of 038_business_trust.sql: removes the badges, reviews, reports and notices with everything in them.
-- Deploy the site's previous version first.
begin;
drop trigger if exists store_badge_pause on fans.store;
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_trust\_%' or p.proname like 'trust\_%')
    loop
        execute format('drop function %s', f.sig);
    end loop;
end $$;

-- A fan's download as it was in 010_member_profile.sql.
create or replace function fans.fn_public_fan_member_export(p_member_id uuid)
returns jsonb language sql stable security definer set search_path = '' as $$
    select jsonb_build_object(
        'member', to_jsonb(m) || jsonb_build_object('has_photo',
            exists (select 1 from fans.member_photo p where p.member_id = m.member_id)),
        'comments', coalesce((select jsonb_agg(to_jsonb(c) - 'member_id' order by c.created_at)
            from fans.comment c where c.member_id = m.member_id), '[]'::jsonb),
        'threads', coalesce((select jsonb_agg(to_jsonb(t) - 'member_id' order by t.created_at)
            from fans.thread t where t.member_id = m.member_id), '[]'::jsonb),
        'reactions', coalesce((select jsonb_agg(to_jsonb(r) - 'member_id' order by r.created_at)
            from fans.reaction r where r.member_id = m.member_id), '[]'::jsonb),
        'followed_artists', coalesce((select jsonb_agg(jsonb_build_object('artist_id', f.artist_id, 'since', f.created_at)
            order by f.created_at) from fans.artist_follow f where f.member_id = m.member_id), '[]'::jsonb),
        'businesses', coalesce((select jsonb_agg((to_jsonb(s) - 'member_id' - 'logo' - 'payment_ref')
                || jsonb_build_object('has_logo', s.logo is not null,
                    'photo_count', (select count(*) from fans.store_photo p where p.store_id = s.store_id))
            order by s.created_at) from fans.store s where s.member_id = m.member_id), '[]'::jsonb),
        'sign_ins', coalesce((select jsonb_agg(jsonb_build_object('created_at', k.created_at, 'expires_at', k.expires_at,
                'revoked_at', k.revoked_at, 'ip', k.ip, 'user_agent', k.user_agent) order by k.created_at)
            from fans.refresh_token k where k.member_id = m.member_id), '[]'::jsonb),
        'activity_log', coalesce((select jsonb_agg(jsonb_build_object('event', a.event, 'at', a.created_at, 'ip', a.ip,
                'user_agent', a.user_agent) order by a.created_at)
            from fans.audit_log a where a.member_id = m.member_id), '[]'::jsonb))
    from fans.member m where m.member_id = p_member_id;
$$;

drop table if exists fans.store_private_file, fans.store_trust_event, fans.store_notice, fans.store_report, fans.store_review,
    fans.store_badge_request, fans.store_badge;
commit;
