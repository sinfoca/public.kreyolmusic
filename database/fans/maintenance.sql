-- Housekeeping: deletes old sign-in codes, sessions, security log entries and notifications every day at 07:10 UTC, with pg_cron.
-- The privacy policy promises these periods: change both together.
-- Run once, as the database owner; running it again only updates the job. Applied to production on 2026-12-31.
-- Runs so far: select * from cron.job_run_details order by start_time desc;
-- Stop it:     select cron.unschedule('fans-daily-cleanup');
create extension if not exists pg_cron with schema pg_catalog;

select cron.schedule('fans-daily-cleanup', '10 7 * * *', $job$
delete from fans.login_code where created_at < now() - interval '7 days';
delete from fans.refresh_token where expires_at < now() - interval '7 days'
   or (revoked_at is not null and revoked_at < now() - interval '30 days');
delete from fans.audit_log where created_at < now() - interval '365 days';
delete from fans.notification where created_at < now() - interval '90 days';
$job$);
