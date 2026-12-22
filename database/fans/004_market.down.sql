-- Rollback of 004_market.sql: removes the marketplace functions and tables (and every store in them).
begin;
do $$
declare f record;
begin
    for f in select p.oid::regprocedure as sig from pg_proc p join pg_namespace n on n.oid = p.pronamespace
             where n.nspname = 'fans' and p.proname like 'fn\_public\_market\_%'
    loop execute format('drop function %s', f.sig); end loop;
end $$;
drop table if exists fans.store_click;
drop table if exists fans.store;
commit;
