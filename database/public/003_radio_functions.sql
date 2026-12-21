-- Radio page (/{lang}/radio). Read-only. Safe to run more than once.

-- Active radio shows (show_type 'Radio Show', any case), with the host's name when the host's profile is public.
create or replace function public.fn_public_radio_show_list()
returns table (show_id integer, site_id integer, show_title text, show_desc text, cover_url text,
               host_name text, show_language text)
language sql stable security definer set search_path = '' as $$
    select s.show_id::integer, s.site_id::integer, btrim(s.show_title)::text, nullif(btrim(s.show_desc), '')::text,
           nullif(btrim(s.show_cover_url), '')::text,
           case when public.fn_public_artist_is_public(a.artist_id) then btrim(a.artist_name) end::text,
           nullif(btrim(s.show_language), '')::text
    from public.tshow s
    left join public.tartist a on a.artist_id = s.host_artist_id
    where s.show_status = 'ac' and lower(btrim(s.show_type)) = 'radio show'
      and nullif(btrim(s.show_title), '') is not null
    order by s.show_id
$$;

-- ---- Who may call them -------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'public' and p.proname in ('fn_public_radio_show_list')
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
