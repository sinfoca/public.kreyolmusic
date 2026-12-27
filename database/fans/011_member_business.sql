-- Kreyol Music accounts: personal or business. A business account carries its company's details (name, tax
-- number, billing address and email), and its business listings show "Listed by" the company.
-- Requires 010_member_profile.sql. Additive only: five columns on fans.member (one with a default) and three
-- new functions in the "fans" schema. Safe to run twice.
-- Rollback: database/fans/011_member_business.down.sql

begin;

alter table fans.member add column if not exists account_type text not null default 'personal';
alter table fans.member add column if not exists company_name text;
alter table fans.member add column if not exists tax_number text;
alter table fans.member add column if not exists billing_address text;
alter table fans.member add column if not exists billing_email text;
do $$
begin
    if not exists (select from pg_constraint where conname = 'member_company_fields') then
        alter table fans.member add constraint member_company_fields check (
            account_type in ('personal', 'business')
            and (account_type = 'personal' or company_name is not null)
            and (company_name is null or length(company_name) between 2 and 120)
            and (tax_number is null or length(tax_number) between 1 and 40)
            and (billing_address is null or length(billing_address) between 1 and 300)
            and (billing_email is null or length(billing_email) between 3 and 254));
    end if;
end $$;

-- The account's type and, for a business account, its company details.
create or replace function fans.fn_public_fan_member_company(p_member_id uuid)
returns table (account_type text, company_name text, tax_number text, billing_address text, billing_email text)
language sql stable security definer set search_path = '' as $$
    select m.account_type, m.company_name, m.tax_number, m.billing_address, m.billing_email
    from fans.member m where m.member_id = p_member_id;
$$;

-- Saves the account type; a personal account keeps no company details.
create or replace function fans.fn_public_fan_member_company_save(p_member_id uuid, p_account_type text,
    p_company_name text, p_tax_number text, p_billing_address text, p_billing_email text, p_now timestamptz)
returns void language sql security definer set search_path = '' as $$
    update fans.member
    set account_type = p_account_type,
        company_name = case when p_account_type = 'business' then p_company_name end,
        tax_number = case when p_account_type = 'business' then p_tax_number end,
        billing_address = case when p_account_type = 'business' then p_billing_address end,
        billing_email = case when p_account_type = 'business' then p_billing_email end,
        updated_at = p_now
    where member_id = p_member_id;
$$;

-- The company that lists a business, when its owner has a business account (no row otherwise).
create or replace function fans.fn_public_market_business_company(p_store_id bigint)
returns text language sql stable security definer set search_path = '' as $$
    select m.company_name from fans.store s join fans.member m on m.member_id = s.member_id
    where s.store_id = p_store_id and m.account_type = 'business' and m.status = 'active';
$$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname in ('fn_public_fan_member_company', 'fn_public_fan_member_company_save',
            'fn_public_market_business_company')
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
end $$;

commit;
