-- Rolls back 015_admin_dashboard.sql. Drops the article view counts.
begin;
drop function if exists fans.fn_public_admin_dash_trials(timestamptz, integer);
drop function if exists fans.fn_public_admin_dash_upcoming(date, integer);
drop function if exists fans.fn_public_admin_dash_gaps(text[], integer);
drop function if exists fans.fn_public_admin_dash_top_articles(date, integer);
drop function if exists fans.fn_public_admin_dash_daily(date, date);
drop function if exists fans.fn_public_admin_dash_fans(timestamptz);
drop function if exists fans.fn_public_article_view_add(bigint, date);
drop table if exists fans.article_view;
commit;
