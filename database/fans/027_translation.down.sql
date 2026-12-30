-- Rollback of 027_translation.sql: removes the job's tables and functions, with the translated threads and bios.
-- Translations already saved in public.tnews_localized, tevent_localized and tartist_localized stay.
-- Deploy the site's previous version first.
begin;
drop trigger if exists thread_translation_delete on fans.thread;
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_translation\_%'
            or p.proname like 'fn\_public\_admin\_translation\_%' or p.proname = 'fn_public_admin_is_owner')
    loop
        execute format('drop function %s', f.sig);
    end loop;
end $$;
drop table if exists fans.translation_setting, fans.translation_spend, fans.translation;
commit;
