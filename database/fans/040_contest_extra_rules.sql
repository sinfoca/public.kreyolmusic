-- Extra rules: the owner's own rules for a contest, added to those the site writes. After 033_contests.sql. Safe to run again.
-- Run it before deploying the site version that uses it. The version before keeps working: the new columns come last, and the
-- new parameters may be left out.
begin;

alter table fans.contest add column if not exists extra_rules_en text check (length(extra_rules_en) <= 3000);
alter table fans.contest add column if not exists extra_rules_fr text check (length(extra_rules_fr) <= 3000);

create or replace view fans.contest_full as
select c.contest_id, c.title_en, c.title_fr, c.intro_en, c.intro_fr, c.sponsor, c.opens_at, c.closes_at, c.countries,
       c.status, c.rules_en, c.rules_fr, c.drawn_at, c.entries_drawn, c.updated_at, c.image_id,
       (select count(*) from fans.contest_entry e where e.contest_id = c.contest_id) as entries,
       coalesce((select jsonb_agg(jsonb_build_object('kind', p.kind, 'name_en', p.name_en, 'name_fr', p.name_fr,
            'quantity', p.quantity, 'value_usd', p.value_usd, 'needs_size', p.needs_size,
            'partner_name', p.partner_name, 'partner_url', p.partner_url, 'partner_logo', p.partner_logo, 'partner_ships', p.partner_ships) order by p.position)
            from fans.contest_prize p where p.contest_id = c.contest_id), '[]')::text as prizes,
       c.extra_rules_en as extra_rules_en, c.extra_rules_fr as extra_rules_fr
from fans.contest c;

-- As in 033, with the extra rules.
drop function if exists fans.fn_public_admin_contest_save(uuid, bigint, text, text, text, text, text, timestamptz, timestamptz, text[], text, uuid, timestamptz);
create or replace function fans.fn_public_admin_contest_save(p_actor_id uuid, p_contest_id bigint, p_title_en text, p_title_fr text,
    p_intro_en text, p_intro_fr text, p_sponsor text, p_opens_at timestamptz, p_closes_at timestamptz, p_countries text[],
    p_prizes text, p_image_id uuid, p_now timestamptz, p_extra_rules_en text default null, p_extra_rules_fr text default null)
returns table (contest_id bigint, outcome text) language plpgsql security definer set search_path = '' as $$
#variable_conflict use_column
declare v_id bigint := p_contest_id; v_status text;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return query select null::bigint, 'not_allowed'; return; end if;
    if v_id is null then
        insert into fans.contest (title_en, title_fr, intro_en, intro_fr, sponsor, opens_at, closes_at, countries, image_id, created_by, created_at, updated_at,
            extra_rules_en, extra_rules_fr)
        values (btrim(p_title_en), btrim(p_title_fr), nullif(btrim(p_intro_en), ''), nullif(btrim(p_intro_fr), ''), btrim(p_sponsor), p_opens_at, p_closes_at,
                p_countries, p_image_id, p_actor_id, p_now, p_now, nullif(btrim(p_extra_rules_en), ''), nullif(btrim(p_extra_rules_fr), ''))
        returning contest.contest_id into v_id;
    else
        select c.status into v_status from fans.contest c where c.contest_id = v_id for update;
        if not found then return query select null::bigint, 'not_found'; return; end if;
        if v_status <> 'draft' then return query select v_id, 'locked'; return; end if;
        update fans.contest c set title_en = btrim(p_title_en), title_fr = btrim(p_title_fr), intro_en = nullif(btrim(p_intro_en), ''),
            intro_fr = nullif(btrim(p_intro_fr), ''), sponsor = btrim(p_sponsor), opens_at = p_opens_at, closes_at = p_closes_at, countries = p_countries,
            image_id = p_image_id, updated_at = p_now,
            extra_rules_en = nullif(btrim(p_extra_rules_en), ''), extra_rules_fr = nullif(btrim(p_extra_rules_fr), '')
        where c.contest_id = v_id;
        delete from fans.contest_prize p where p.contest_id = v_id;
    end if;
    insert into fans.contest_prize (contest_id, position, kind, name_en, name_fr, quantity, value_usd, needs_size,
        partner_name, partner_url, partner_logo, partner_ships)
    select v_id, x.n, x.p ->> 'kind', btrim(x.p ->> 'name_en'), btrim(x.p ->> 'name_fr'), (x.p ->> 'quantity')::integer,
           (x.p ->> 'value_usd')::numeric, (x.p ->> 'needs_size')::boolean,
           nullif(btrim(x.p ->> 'partner_name'), ''), nullif(btrim(x.p ->> 'partner_url'), ''), (x.p ->> 'partner_logo')::uuid,
           coalesce((x.p ->> 'partner_ships')::boolean, false)
    from jsonb_array_elements(p_prizes::jsonb) with ordinality x (p, n);
    return query select v_id, 'ok';
end $$;
revoke all on function fans.fn_public_admin_contest_save(uuid, bigint, text, text, text, text, text, timestamptz, timestamptz, text[], text, uuid, timestamptz, text, text) from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        execute 'revoke all on function fans.fn_public_admin_contest_save(uuid, bigint, text, text, text, text, text, timestamptz, timestamptz, text[], text, uuid, timestamptz, text, text) from anon, authenticated';
    end if;
    if exists (select from pg_roles where rolname = 'kreyol_web') then
        execute 'grant execute on function fans.fn_public_admin_contest_save(uuid, bigint, text, text, text, text, text, timestamptz, timestamptz, text[], text, uuid, timestamptz, text, text) to kreyol_web';
    end if;
end $$;

commit;
