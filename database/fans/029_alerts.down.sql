-- Rollback of 029_alerts.sql: drops its functions and tables. Loses every culture follow, every email choice with its
-- proof of consent, and the unsubscribe links in emails already sent. Put back the site version from before 029 first.
begin;
drop function if exists fans.fn_public_email_error_note(text, timestamptz);
drop function if exists fans.fn_public_email_setting_save(uuid, boolean, text, integer, timestamptz);
drop function if exists fans.fn_public_email_setting_get(timestamptz);
drop function if exists fans.fn_public_email_sent_add(text, timestamptz);
drop function if exists fans.fn_public_email_release(text, uuid, timestamptz);
drop function if exists fans.fn_public_email_claim(text, timestamptz);
drop function if exists fans.fn_public_email_pref_export(uuid);
drop function if exists fans.fn_public_email_unsubscribe(uuid, text, inet, timestamptz);
drop function if exists fans.fn_public_email_pref_by_key(uuid);
drop function if exists fans.fn_public_email_pref_set(uuid, text, boolean, text, text, inet, timestamptz);
drop function if exists fans.fn_public_email_pref_get(uuid);
drop function if exists fans.fn_public_alert_list(uuid, text, timestamptz, timestamptz, integer, boolean);
drop function if exists fans.fn_public_alert_scan(timestamptz);
drop function if exists fans.alert_public_items();
drop function if exists fans.fn_public_follow_culture_mine(uuid);
drop function if exists fans.fn_public_follow_culture_set(uuid, integer, boolean, timestamptz);
drop function if exists fans.fn_public_follow_culture_state(uuid, integer);
drop table if exists fans.email_setting, fans.email_sent, fans.email_consent, fans.email_pref, fans.alert_item, fans.site_follow;
commit;
