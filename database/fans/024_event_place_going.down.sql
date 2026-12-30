-- Rollback of 024_event_place_going.sql: drops its functions and tables. Loses every saved event place and every
-- "I'm going" answer. Put back the site version from before 024 first: later ones need these functions.
begin;
drop function if exists fans.fn_public_event_reminder_release(bigint, uuid);
drop function if exists fans.fn_public_event_reminder_claim(timestamptz, integer);
drop function if exists fans.fn_public_event_going_mine(uuid, text);
drop function if exists fans.fn_public_event_going_set(uuid, bigint, boolean, boolean, timestamptz);
drop function if exists fans.fn_public_event_going_state(uuid, bigint);
drop function if exists fans.fn_public_admin_event_place_save(uuid, bigint, boolean, text, text, text, text, timestamptz);
drop function if exists fans.fn_public_member_event_place_save(uuid, bigint, integer, text, date, date, text, text, text, text, text, text, boolean, text, boolean, text, text, text, text, timestamptz);
drop function if exists fans.event_place_write(bigint, boolean, text, text, text, text, timestamptz);
drop function if exists fans.fn_public_event_place_list(bigint[]);
drop table if exists fans.event_going;
drop table if exists fans.event_place;
commit;
