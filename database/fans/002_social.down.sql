-- Removes comments, reactions, threads and the member role column. DELETES ALL OF THAT DATA.
begin;
drop table if exists fans.reaction;
drop table if exists fans.comment;
drop table if exists fans.thread;
alter table fans.member drop constraint if exists member_role;
alter table fans.member drop column if exists role;
commit;
