-- Rollback of 005_follow.sql: removes the follow functions and table (and every follow in it).
begin;
do $$
declare f record;
begin
    for f in select p.oid::regprocedure as sig from pg_proc p join pg_namespace n on n.oid = p.pronamespace
             where n.nspname = 'fans' and p.proname like 'fn\_public\_follow\_%'
    loop execute format('drop function %s', f.sig); end loop;
end $$;
drop table if exists fans.artist_follow;
commit;
