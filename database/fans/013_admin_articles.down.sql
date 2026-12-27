-- Rolls back 013_admin_articles.sql.
begin;
drop function if exists fans.fn_public_admin_article_list(text, integer, integer, text, text, timestamptz, timestamptz, text, integer, integer);
drop function if exists fans.fn_public_admin_article_counts();
drop function if exists fans.fn_public_admin_article_state(text, text);
commit;
