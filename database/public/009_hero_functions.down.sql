-- Rollback of 009_hero_functions.sql. The hero_date_end columns stay: they may hold dates by now.
drop function if exists public.fn_public_hero_list(text, date);
drop function if exists public.fn_public_hero_in_season(date, date, date);
