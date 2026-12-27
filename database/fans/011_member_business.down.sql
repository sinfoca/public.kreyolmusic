-- Rollback of 011_member_business.sql. Drops company details.
begin;
drop function if exists fans.fn_public_fan_member_company(uuid);
drop function if exists fans.fn_public_fan_member_company_save(uuid, text, text, text, text, text, timestamptz);
drop function if exists fans.fn_public_market_business_company(bigint);
alter table fans.member drop constraint if exists member_company_fields;
alter table fans.member drop column if exists account_type;
alter table fans.member drop column if exists company_name;
alter table fans.member drop column if exists tax_number;
alter table fans.member drop column if exists billing_address;
alter table fans.member drop column if exists billing_email;
commit;
