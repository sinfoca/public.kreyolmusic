-- Rollback of 025_polls.sql: removes every poll and vote (the threads themselves stay).
-- Deploy the site's previous version first.
begin;
drop function if exists fans.fn_public_social_poll_export(uuid);
drop function if exists fans.fn_public_social_poll_vote(bigint, uuid, bigint, timestamptz);
drop function if exists fans.fn_public_social_poll_save(bigint, uuid, text[], timestamptz);
drop function if exists fans.fn_public_social_thread_insert(uuid, integer, text, text, text, text, text[], timestamptz);
drop function if exists fans.fn_public_social_poll_list(bigint[], uuid);
drop table if exists fans.poll_vote;
drop table if exists fans.poll_option;
commit;
