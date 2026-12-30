-- Rollback of 023_playlists.sql: removes the playlist functions and tables (and every playlist in them).
begin;
do $$
declare f record;
begin
    for f in select p.oid::regprocedure as sig from pg_proc p join pg_namespace n on n.oid = p.pronamespace
             where n.nspname = 'fans' and p.proname like 'fn\_public\_playlist\_%'
    loop execute format('drop function %s', f.sig); end loop;
end $$;
drop table if exists fans.playlist_track;
drop table if exists fans.playlist;
commit;
