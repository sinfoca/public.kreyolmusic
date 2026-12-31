-- Undoes 010_hero_filler.sql. Deploy a site version that doesn't use it first.
drop function if exists public.fn_public_hero_filler(text, integer);
