-- Kreyol Music fan privacy: a fan downloads everything the site keeps about them, or deletes their account.
-- Requires 009_member_location.sql. Additive only: two new functions in the "fans" schema. Safe to run twice.
-- Rollback: database/fans/010_member_privacy.down.sql

begin;

-- Everything kept about a fan, as one JSON document. Leaves out secrets (code and token hashes) and image
-- bytes; for their businesses it notes whether a logo or photos exist.
create or replace function fans.fn_public_fan_member_export(p_member_id uuid)
returns jsonb language sql stable security definer set search_path = '' as $$
    select jsonb_build_object(
        'member', to_jsonb(m),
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

-- Deletes a fan's account and everything that belongs to it: their comments, threads, reactions, follows,
-- businesses (with photos and visits) and sign-ins (by the tables' cascades), and their pending sign-in codes.
-- The security log keeps its rows without the email or the link to the account. False when there was no such fan.
create or replace function fans.fn_public_fan_member_delete(p_member_id uuid)
returns boolean language plpgsql security definer set search_path = '' as $$
declare v_email text;
begin
    select m.email into v_email from fans.member m where m.member_id = p_member_id;
    if v_email is null then return false; end if;
    update fans.audit_log a set email = null, ip = null, user_agent = null
    where a.member_id = p_member_id or lower(a.email) = lower(v_email);
    delete from fans.login_code c where lower(c.email) = lower(v_email);
    delete from fans.member m where m.member_id = p_member_id;
    return true;
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_fan_member_export', 'fn_public_fan_member_delete')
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
