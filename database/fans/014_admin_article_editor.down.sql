-- Rolls back 014_admin_article_editor.sql (articles already saved stay as they are).
begin;
drop function if exists fans.fn_public_admin_article_item(bigint, text);
drop function if exists fans.fn_public_admin_article_save(uuid, bigint, integer, integer, text, text, text, text, boolean, text, date, boolean, text, boolean, timestamptz);
commit;
