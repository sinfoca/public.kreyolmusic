-- Housekeeping, run daily (pg_cron or a systemd timer).
delete from fans.login_code where created_at < now() - interval '7 days';
delete from fans.refresh_token where expires_at < now() - interval '7 days'
   or (revoked_at is not null and revoked_at < now() - interval '30 days');
delete from fans.audit_log where created_at < now() - interval '365 days';
-- Notifications are kept for 90 days.
delete from fans.notification where created_at < now() - interval '90 days';
