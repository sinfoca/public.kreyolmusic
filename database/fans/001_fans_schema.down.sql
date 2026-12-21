-- Removes the fan portal schema and ALL fan accounts. Only for rolling back 001 before launch.
begin;
drop schema if exists fans cascade;
commit;
