-- Rollback of 026_related_question.sql: removes the question of the week (threads stay) and the related lists.
-- Deploy the site's previous version first.
begin;
drop function if exists fans.fn_public_social_thread_article_list(bigint, text, integer);
drop function if exists fans.fn_public_social_thread_song_list(bigint, integer);
drop function if exists fans.fn_public_social_thread_related_list(bigint, integer);
drop function if exists fans.fn_public_social_thread_artists(bigint);
drop function if exists fans.fn_public_social_plain_words(text);
drop function if exists fans.fn_public_admin_question_set(uuid, bigint, timestamptz);
drop function if exists fans.fn_public_social_question_current();
alter table fans.topic drop column if exists news_subcategories;
drop table if exists fans.weekly_question;
commit;
