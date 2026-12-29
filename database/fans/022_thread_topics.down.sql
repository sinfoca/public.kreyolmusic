-- Rollback of 022_thread_topics.sql: removes the topics and which topic each thread has (threads themselves stay).
-- Deploy the site's previous version first.
begin;
drop function if exists fans.fn_public_admin_topic_save(uuid, text, boolean, jsonb, integer, boolean, timestamptz);
drop function if exists fans.fn_public_social_thread_list(bigint, uuid, integer, text, integer, integer);
drop function if exists fans.fn_public_social_thread_insert(uuid, integer, text, text, text, text, timestamptz);
drop function if exists fans.fn_public_social_topic_list();
alter table fans.thread drop column if exists topic_key;
drop table if exists fans.topic;
commit;
