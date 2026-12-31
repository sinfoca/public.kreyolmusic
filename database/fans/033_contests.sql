-- Contests: owners create one at /admin/contests, fans enter for free on the site, and the site draws the winners at
-- random after it closes. A winner answers a math question before getting the prize (Canada's rules on random draws).
-- Requires 012_admin.sql and 027_translation.sql (fn_public_admin_is_owner). Additive only: six new tables, one view and
-- new functions in the "fans" schema, so the site's previous version keeps working: run it BEFORE deploying the version
-- that uses it. Safe to run twice. Rollback: database/fans/033_contests.down.sql

begin;

-- Contest pictures and partners' logos, resized by the site. Served at /contests/images/{id}: the id can't be guessed.
create table if not exists fans.contest_image (
    image_id    uuid primary key default gen_random_uuid(),
    image       bytea not null check (length(image) <= 5000000),
    image_type  text not null check (image_type in ('image/jpeg', 'image/png')),
    created_at  timestamptz not null
);

create table if not exists fans.contest (
    contest_id    bigint generated always as identity primary key,
    title_en      text not null check (length(btrim(title_en)) between 3 and 90),
    title_fr      text not null check (length(btrim(title_fr)) between 3 and 90),
    intro_en      text check (length(intro_en) <= 1000),
    intro_fr      text check (length(intro_fr) <= 1000),
    -- Who runs it, with a mailing address: the rules must say so.
    sponsor       text not null check (length(btrim(sponsor)) between 5 and 300),
    opens_at      timestamptz not null,
    closes_at     timestamptz not null,
    countries     text[] not null check (cardinality(countries) between 1 and 50),
    image_id      uuid references fans.contest_image (image_id) on delete set null,
    status        text not null default 'draft' check (status in ('draft', 'published', 'cancelled')),
    -- The rules as they were when the contest was published: they don't change afterwards.
    rules_en      text,
    rules_fr      text,
    published_at  timestamptz,
    drawn_at      timestamptz,
    entries_drawn integer,          -- how many entries took part in the draw
    created_by    uuid not null,
    created_at    timestamptz not null,
    updated_at    timestamptz not null,
    check (closes_at > opens_at),
    check (status <> 'published' or (rules_en is not null and rules_fr is not null))
);

create table if not exists fans.contest_prize (
    prize_id    bigint generated always as identity primary key,
    contest_id  bigint not null references fans.contest (contest_id) on delete cascade,
    position    integer not null,
    kind        text not null check (kind in ('product', 'other')),   -- product: shipped, so an address is asked for
    name_en     text not null check (length(btrim(name_en)) between 2 and 80),
    name_fr     text not null check (length(btrim(name_fr)) between 2 and 80),
    quantity    integer not null check (quantity between 1 and 100),
    value_usd   numeric(9, 2) not null check (value_usd > 0),         -- of one
    needs_size  boolean not null default false,
    -- A business that offers the prize with us. partner_ships: they send it themselves, so they get the winner's address.
    partner_name   text check (length(btrim(partner_name)) between 2 and 100),
    partner_url    text check (partner_url ~ '^https://' and length(partner_url) <= 500),
    partner_logo   uuid references fans.contest_image (image_id) on delete set null,
    partner_ships  boolean not null default false,
    check (partner_name is not null or (partner_url is null and partner_logo is null and not partner_ships)),
    unique (contest_id, position)
);

create table if not exists fans.contest_entry (
    contest_id    bigint not null references fans.contest (contest_id) on delete cascade,
    member_id     uuid not null references fans.member (member_id) on delete cascade,
    country_code  text not null check (country_code ~ '^[A-Z]{2}$'),
    lang          text not null,
    entered_at    timestamptz not null,
    primary key (contest_id, member_id)
);
create index if not exists contest_entry_member on fans.contest_entry (member_id);

-- drawn: waits for an owner to check it and send the email. notified: has until claim_by to answer. claimed: right answer.
-- sent: the prize went out. lost: wrong answer. replaced: someone else was drawn instead.
create table if not exists fans.contest_winner (
    winner_id    uuid primary key default gen_random_uuid(),
    contest_id   bigint not null references fans.contest (contest_id) on delete cascade,
    prize_id     bigint not null references fans.contest_prize (prize_id) on delete cascade,
    member_id    uuid references fans.member (member_id) on delete set null,
    status       text not null default 'drawn' check (status in ('drawn', 'notified', 'claimed', 'sent', 'lost', 'replaced')),
    question     text not null,
    answer       integer not null,
    given        integer,
    show_name    boolean not null default false,
    drawn_at     timestamptz not null,
    notified_at  timestamptz,
    claim_by     timestamptz,
    claimed_at   timestamptz,
    sent_at      timestamptz,
    replaces     uuid references fans.contest_winner (winner_id) on delete set null,
    unique (contest_id, member_id)
);
create index if not exists contest_winner_member on fans.contest_winner (member_id);

-- Where to send a prize. Apart from the winner, so it goes when the prize is sent or the fan deletes their account.
create table if not exists fans.contest_delivery (
    winner_id  uuid primary key references fans.contest_winner (winner_id) on delete cascade,
    member_id  uuid not null references fans.member (member_id) on delete cascade,
    full_name  text not null check (length(full_name) between 2 and 100),
    address    text not null check (length(address) between 8 and 400),
    size       text check (size in ('S', 'M', 'L', 'XL', '2XL'))
);

create or replace view fans.contest_full as
select c.contest_id, c.title_en, c.title_fr, c.intro_en, c.intro_fr, c.sponsor, c.opens_at, c.closes_at, c.countries,
       c.status, c.rules_en, c.rules_fr, c.drawn_at, c.entries_drawn, c.updated_at, c.image_id,
       (select count(*) from fans.contest_entry e where e.contest_id = c.contest_id) as entries,
       coalesce((select jsonb_agg(jsonb_build_object('kind', p.kind, 'name_en', p.name_en, 'name_fr', p.name_fr,
            'quantity', p.quantity, 'value_usd', p.value_usd, 'needs_size', p.needs_size,
            'partner_name', p.partner_name, 'partner_url', p.partner_url, 'partner_logo', p.partner_logo, 'partner_ships', p.partner_ships) order by p.position)
            from fans.contest_prize p where p.contest_id = c.contest_id), '[]')::text as prizes
from fans.contest c;

alter table fans.contest_image    enable row level security;
alter table fans.contest          enable row level security;
alter table fans.contest_prize    enable row level security;
alter table fans.contest_entry    enable row level security;
alter table fans.contest_winner   enable row level security;
alter table fans.contest_delivery enable row level security;
revoke all on fans.contest_image, fans.contest, fans.contest_prize, fans.contest_entry, fans.contest_winner, fans.contest_delivery, fans.contest_full from public;
do $$ begin
    if exists (select from pg_roles where rolname = 'anon') then
        execute 'revoke all on fans.contest_image, fans.contest, fans.contest_prize, fans.contest_entry, fans.contest_winner, fans.contest_delivery, fans.contest_full from anon, authenticated';
    end if;
end $$;

-- ---- Who can win ----------------------------------------------------------------------------------

-- An active fan who isn't on the team: moderators, and accounts with an admin's email, can't take part. Internal.
create or replace function fans.contest_eligible(p_member_id uuid) returns boolean
language sql stable security definer set search_path = '' as $$
    select exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active' and m.role = 'fan'
        and not exists (select from public.tprofile p join auth.users u on u.id = p.id
                        where p.role = 'admin' and lower(u.email::text) = m.email));
$$;

-- Draws one entry at random for a prize, among fans not drawn yet in this contest. False when nobody is left. Internal.
-- gen_random_uuid() comes from the server's cryptographic random generator, so the order can't be predicted.
create or replace function fans.contest_pick(p_contest_id bigint, p_prize_id bigint, p_replaces uuid, p_now timestamptz)
returns boolean language plpgsql security definer set search_path = '' as $$
declare
    v_member uuid;
    a integer := 6 + floor(random() * 14); b integer := 3 + floor(random() * 6);
    c integer := 11 + floor(random() * 30); d integer := 2 + floor(random() * 9);
begin
    select e.member_id into v_member from fans.contest_entry e
    where e.contest_id = p_contest_id and fans.contest_eligible(e.member_id)
      and not exists (select from fans.contest_winner w where w.contest_id = p_contest_id and w.member_id = e.member_id)
    order by gen_random_uuid() limit 1;
    if v_member is null then return false; end if;
    insert into fans.contest_winner (contest_id, prize_id, member_id, question, answer, drawn_at, replaces)
    values (p_contest_id, p_prize_id, v_member, format('(%s × %s) + %s − %s', a, b, c, d), a * b + c - d, p_now, p_replaces);
    return true;
end $$;

-- ---- For fans -------------------------------------------------------------------------------------

-- Every published contest: open ones first (soonest to close), then upcoming, then closed (latest first).
create or replace function fans.fn_public_contest_list(p_now timestamptz) returns setof fans.contest_full
language sql stable security definer set search_path = '' as $$
    select c.* from fans.contest_full c where c.status = 'published'
    order by case when c.closes_at <= p_now then 2 when c.opens_at > p_now then 1 else 0 end,
             case when c.closes_at > p_now then c.closes_at end, c.closes_at desc, c.contest_id;
$$;

-- A published or cancelled contest.
create or replace function fans.fn_public_contest_item(p_contest_id bigint) returns setof fans.contest_full
language sql stable security definer set search_path = '' as $$
    select c.* from fans.contest_full c where c.contest_id = p_contest_id and c.status in ('published', 'cancelled');
$$;

create or replace function fans.fn_public_contest_image(p_image_id uuid)
returns table (image bytea, image_type text) language sql stable security definer set search_path = '' as $$
    select i.image, i.image_type from fans.contest_image i where i.image_id = p_image_id;
$$;

-- Whether this fan entered, and their prize once they were told about it.
create or replace function fans.fn_public_contest_mine(p_member_id uuid, p_contest_id bigint)
returns table (entered_at timestamptz, winner_id uuid) language sql stable security definer set search_path = '' as $$
    select e.entered_at, w.winner_id from fans.contest_entry e
    left join fans.contest_winner w on w.contest_id = e.contest_id and w.member_id = e.member_id and w.status in ('notified', 'claimed', 'sent')
    where e.member_id = p_member_id and e.contest_id = p_contest_id;
$$;

-- Returns ok, already, closed, country, team or profile (the fan hasn't finished joining, or is suspended).
create or replace function fans.fn_public_contest_enter(p_member_id uuid, p_contest_id bigint, p_country_code text, p_lang text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare c record;
begin
    -- Shared lock: the draw waits for entries being written.
    select x.countries, x.opens_at, x.closes_at, x.status, x.drawn_at into c from fans.contest x where x.contest_id = p_contest_id for share;
    if not found or c.status <> 'published' or c.drawn_at is not null or p_now < c.opens_at or p_now >= c.closes_at then return 'closed'; end if;
    if not exists (select from fans.member m where m.member_id = p_member_id and m.status = 'active') then return 'profile'; end if;
    if not fans.contest_eligible(p_member_id) then return 'team'; end if;
    if p_country_code is null or not p_country_code = any (c.countries) then return 'country'; end if;
    insert into fans.contest_entry (contest_id, member_id, country_code, lang, entered_at)
    values (p_contest_id, p_member_id, p_country_code, p_lang, p_now) on conflict do nothing;
    return case when found then 'ok' else 'already' end;
end $$;

-- Winners who claimed their prize and agreed to be named.
create or replace function fans.fn_public_contest_winner_names(p_contest_id bigint)
returns table (display_name text, city text, country_code text, prize_en text, prize_fr text)
language sql stable security definer set search_path = '' as $$
    select m.display_name, m.city, e.country_code, p.name_en, p.name_fr
    from fans.contest_winner w
    join fans.contest c on c.contest_id = w.contest_id and c.status = 'published'
    join fans.member m on m.member_id = w.member_id and m.status = 'active'
    join fans.contest_entry e on e.contest_id = w.contest_id and e.member_id = w.member_id
    join fans.contest_prize p on p.prize_id = w.prize_id
    where w.contest_id = p_contest_id and w.status in ('claimed', 'sent') and w.show_name and m.display_name is not null
    order by p.position, w.claimed_at;
$$;

-- The prizes this fan was told about; one of them with p_winner_id. The answer is never returned.
create or replace function fans.fn_public_contest_prize_list(p_member_id uuid, p_winner_id uuid)
returns table (winner_id uuid, contest_id bigint, title_en text, title_fr text, kind text, prize_en text, prize_fr text,
               needs_size boolean, partner_name text, partner_ships boolean, status text, question text, claim_by timestamptz)
language sql stable security definer set search_path = '' as $$
    select w.winner_id, w.contest_id, c.title_en, c.title_fr, p.kind, p.name_en, p.name_fr, p.needs_size, p.partner_name, p.partner_ships, w.status, w.question, w.claim_by
    from fans.contest_winner w join fans.contest c on c.contest_id = w.contest_id join fans.contest_prize p on p.prize_id = w.prize_id
    where w.member_id = p_member_id and (p_winner_id is null or w.winner_id = p_winner_id)
      and w.status in ('notified', 'claimed', 'sent', 'lost')
    order by w.drawn_at desc;
$$;

-- One try at the question. Returns ok, wrong, late, invalid (an address or size is missing: the try isn't used) or not_found.
create or replace function fans.fn_public_contest_prize_claim(p_member_id uuid, p_winner_id uuid, p_answer integer, p_full_name text,
    p_address text, p_size text, p_show_name boolean, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare w record;
begin
    select x.status, x.answer, x.claim_by, p.kind, p.needs_size into w
    from fans.contest_winner x join fans.contest_prize p on p.prize_id = x.prize_id
    where x.winner_id = p_winner_id and x.member_id = p_member_id for update of x;
    if not found or w.status <> 'notified' then return 'not_found'; end if;
    if p_now >= w.claim_by then return 'late'; end if;
    if p_answer is null or (w.kind = 'product' and (length(coalesce(btrim(p_full_name), '')) not between 2 and 100
            or length(coalesce(btrim(p_address), '')) not between 8 and 400))
       or (w.kind = 'product' and w.needs_size and (p_size is null or p_size not in ('S', 'M', 'L', 'XL', '2XL'))) then return 'invalid'; end if;
    if p_answer <> w.answer then
        update fans.contest_winner x set status = 'lost', given = p_answer where x.winner_id = p_winner_id;
        return 'wrong';
    end if;
    update fans.contest_winner x set status = 'claimed', given = p_answer, show_name = p_show_name, claimed_at = p_now where x.winner_id = p_winner_id;
    if w.kind = 'product' then
        insert into fans.contest_delivery (winner_id, member_id, full_name, address, size)
        values (p_winner_id, p_member_id, btrim(p_full_name), btrim(p_address), case when w.needs_size then p_size end);
    end if;
    return 'ok';
end $$;

-- What the site keeps about a fan's contests, for their data download.
create or replace function fans.fn_public_contest_export(p_member_id uuid) returns text
language sql stable security definer set search_path = '' as $$
    select coalesce(jsonb_agg(jsonb_build_object('contest', c.title_en, 'country', e.country_code, 'entered_at', e.entered_at,
        'prize', p.name_en, 'prize_status', w.status, 'show_name', w.show_name, 'full_name', d.full_name, 'address', d.address, 'size', d.size)
        order by e.entered_at), '[]')::text
    from fans.contest_entry e join fans.contest c on c.contest_id = e.contest_id
    left join fans.contest_winner w on w.contest_id = e.contest_id and w.member_id = e.member_id and w.status in ('notified', 'claimed', 'sent', 'lost')
    left join fans.contest_prize p on p.prize_id = w.prize_id
    left join fans.contest_delivery d on d.winner_id = w.winner_id
    where e.member_id = p_member_id;
$$;

-- ---- The draw -------------------------------------------------------------------------------------

-- Draws every contest that closed, once each, and says so in the admin log. Prizes are drawn in their order.
create or replace function fans.fn_public_contest_draw_due(p_now timestamptz)
returns table (contest_id bigint, title text, entries integer, winners integer)
language plpgsql security definer set search_path = '' as $$
declare c record; s record; n integer; w integer;
begin
    for c in select x.contest_id, x.title_en from fans.contest x
             where x.status = 'published' and x.drawn_at is null and x.closes_at <= p_now order by x.closes_at for update skip locked
    loop
        select count(*) into n from fans.contest_entry e where e.contest_id = c.contest_id and fans.contest_eligible(e.member_id);
        w := 0;
        for s in select p.prize_id from fans.contest_prize p cross join lateral generate_series(1, p.quantity) g
                 where p.contest_id = c.contest_id order by p.position, g
        loop
            exit when not fans.contest_pick(c.contest_id, s.prize_id, null, p_now);
            w := w + 1;
        end loop;
        update fans.contest x set drawn_at = p_now, entries_drawn = n, updated_at = p_now where x.contest_id = c.contest_id;
        insert into fans.admin_log (action, detail, created_at)
        values ('contest.draw', format('%s (contest:%s): %s winners from %s entries', c.title_en, c.contest_id, w, n), p_now);
        return query select c.contest_id, c.title_en, n, w;
    end loop;
end $$;

-- ---- For owners -----------------------------------------------------------------------------------

create or replace function fans.fn_public_admin_contest_list(p_actor_id uuid) returns setof fans.contest_full
language sql stable security definer set search_path = '' as $$
    select c.* from fans.contest_full c where fans.fn_public_admin_is_owner(p_actor_id) order by c.opens_at desc, c.contest_id desc;
$$;

create or replace function fans.fn_public_admin_contest_item(p_actor_id uuid, p_contest_id bigint) returns setof fans.contest_full
language sql stable security definer set search_path = '' as $$
    select c.* from fans.contest_full c where c.contest_id = p_contest_id and fans.fn_public_admin_is_owner(p_actor_id);
$$;

-- Keeps a picture for the contest form, and removes those that no contest uses after a day. Null when not allowed.
create or replace function fans.fn_public_admin_contest_image_add(p_actor_id uuid, p_image bytea, p_image_type text, p_now timestamptz)
returns uuid language plpgsql security definer set search_path = '' as $$
declare v_id uuid;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return null; end if;
    delete from fans.contest_image i where i.created_at < p_now - interval '1 day'
        and not exists (select from fans.contest c where c.image_id = i.image_id)
        and not exists (select from fans.contest_prize p where p.partner_logo = i.image_id);
    insert into fans.contest_image (image, image_type, created_at) values (p_image, p_image_type, p_now) returning image_id into v_id;
    return v_id;
end $$;

-- Creates a draft or changes one. p_prizes: a JSON list in order. Returns ok, not_allowed, not_found, or locked (published).
create or replace function fans.fn_public_admin_contest_save(p_actor_id uuid, p_contest_id bigint, p_title_en text, p_title_fr text,
    p_intro_en text, p_intro_fr text, p_sponsor text, p_opens_at timestamptz, p_closes_at timestamptz, p_countries text[],
    p_prizes text, p_image_id uuid, p_now timestamptz)
returns table (contest_id bigint, outcome text) language plpgsql security definer set search_path = '' as $$
#variable_conflict use_column
declare v_id bigint := p_contest_id; v_status text;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return query select null::bigint, 'not_allowed'; return; end if;
    if v_id is null then
        insert into fans.contest (title_en, title_fr, intro_en, intro_fr, sponsor, opens_at, closes_at, countries, image_id, created_by, created_at, updated_at)
        values (btrim(p_title_en), btrim(p_title_fr), nullif(btrim(p_intro_en), ''), nullif(btrim(p_intro_fr), ''), btrim(p_sponsor), p_opens_at, p_closes_at,
                p_countries, p_image_id, p_actor_id, p_now, p_now)
        returning contest.contest_id into v_id;
    else
        select c.status into v_status from fans.contest c where c.contest_id = v_id for update;
        if not found then return query select null::bigint, 'not_found'; return; end if;
        if v_status <> 'draft' then return query select v_id, 'locked'; return; end if;
        update fans.contest c set title_en = btrim(p_title_en), title_fr = btrim(p_title_fr), intro_en = nullif(btrim(p_intro_en), ''),
            intro_fr = nullif(btrim(p_intro_fr), ''), sponsor = btrim(p_sponsor), opens_at = p_opens_at, closes_at = p_closes_at, countries = p_countries,
            image_id = p_image_id, updated_at = p_now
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

-- Publishes a draft with the rules the owner read. p_version: its updated_at then, so rules never differ from the contest.
-- Returns ok, not_allowed, not_found, locked, changed, or invalid (it already closed, or has no prize).
create or replace function fans.fn_public_admin_contest_publish(p_actor_id uuid, p_contest_id bigint, p_version timestamptz,
    p_rules_en text, p_rules_fr text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare c record;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    select x.status, x.updated_at, x.closes_at into c from fans.contest x where x.contest_id = p_contest_id for update;
    if not found then return 'not_found'; end if;
    if c.status <> 'draft' then return 'locked'; end if;
    if c.updated_at <> p_version then return 'changed'; end if;
    if c.closes_at <= p_now or not exists (select from fans.contest_prize p where p.contest_id = p_contest_id)
       or length(coalesce(p_rules_en, '')) = 0 or length(coalesce(p_rules_fr, '')) = 0 then return 'invalid'; end if;
    update fans.contest x set status = 'published', rules_en = p_rules_en, rules_fr = p_rules_fr, published_at = p_now, updated_at = p_now
    where x.contest_id = p_contest_id;
    return 'ok';
end $$;

-- draft: takes a published contest back while nobody has entered. cancelled: stops a published one before its draw.
-- deleted: removes a draft. Returns ok, not_allowed, not_found or locked.
create or replace function fans.fn_public_admin_contest_status(p_actor_id uuid, p_contest_id bigint, p_status text, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare c record;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    select x.status, x.drawn_at into c from fans.contest x where x.contest_id = p_contest_id for update;
    if not found then return 'not_found'; end if;
    if p_status = 'deleted' and c.status = 'draft' then
        delete from fans.contest x where x.contest_id = p_contest_id;
    elsif p_status = 'draft' and c.status = 'published' and c.drawn_at is null
          and not exists (select from fans.contest_entry e where e.contest_id = p_contest_id) then
        update fans.contest x set status = 'draft', rules_en = null, rules_fr = null, published_at = null, updated_at = p_now where x.contest_id = p_contest_id;
    elsif p_status = 'cancelled' and c.status = 'published' and c.drawn_at is null then
        update fans.contest x set status = 'cancelled', updated_at = p_now where x.contest_id = p_contest_id;
    else
        return 'locked';
    end if;
    return 'ok';
end $$;

create or replace function fans.fn_public_admin_contest_winner_list(p_actor_id uuid, p_contest_id bigint)
returns table (winner_id uuid, prize text, status text, display_name text, email text, country_code text, member_since timestamptz,
               claim_by timestamptz, full_name text, address text, size text, partner_name text, partner_ships boolean, has_replacement boolean)
language sql stable security definer set search_path = '' as $$
    select w.winner_id, p.name_en, w.status, m.display_name, m.email, e.country_code, m.created_at, w.claim_by, d.full_name, d.address, d.size,
           p.partner_name, p.partner_ships, exists (select from fans.contest_winner r where r.replaces = w.winner_id)
    from fans.contest_winner w join fans.contest_prize p on p.prize_id = w.prize_id
    left join fans.member m on m.member_id = w.member_id
    left join fans.contest_entry e on e.contest_id = w.contest_id and e.member_id = w.member_id
    left join fans.contest_delivery d on d.winner_id = w.winner_id
    where w.contest_id = p_contest_id and fans.fn_public_admin_is_owner(p_actor_id)
    order by p.position, (w.status = 'replaced'), w.drawn_at, w.winner_id;
$$;

-- Takes the next drawn winner who has no email yet and marks them told, so two presses never send two emails.
create or replace function fans.fn_public_admin_contest_notify_claim(p_actor_id uuid, p_contest_id bigint, p_claim_by timestamptz, p_skip uuid[], p_now timestamptz)
returns table (winner_id uuid, email text, lang text) language sql volatile security definer set search_path = '' as $$
    with next as (
        select w.winner_id from fans.contest_winner w join fans.member m on m.member_id = w.member_id and m.status = 'active'
        where w.contest_id = p_contest_id and w.status = 'drawn' and not w.winner_id = any (p_skip) and fans.fn_public_admin_is_owner(p_actor_id)
        order by w.drawn_at, w.winner_id limit 1 for update of w skip locked)
    update fans.contest_winner w set status = 'notified', notified_at = p_now, claim_by = p_claim_by
    from next, fans.member m where w.winner_id = next.winner_id and m.member_id = w.member_id
    returning w.winner_id, m.email, m.lang;
$$;

-- Puts a winner back when their email could not be sent.
create or replace function fans.fn_public_admin_contest_notify_release(p_actor_id uuid, p_winner_id uuid) returns void
language sql security definer set search_path = '' as $$
    update fans.contest_winner w set status = 'drawn', notified_at = null, claim_by = null
    where w.winner_id = p_winner_id and w.status = 'notified' and fans.fn_public_admin_is_owner(p_actor_id);
$$;

-- Draws someone else for this prize: when the winner answered wrong or too late, deleted their account, or an owner turned them
-- down before the email. Returns ok, not_allowed, not_found, locked, or none (nobody is left: nothing changes).
create or replace function fans.fn_public_admin_contest_replace(p_actor_id uuid, p_winner_id uuid, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare w record;
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    -- One replacement at a time in a contest.
    perform from fans.contest c join fans.contest_winner x on x.contest_id = c.contest_id where x.winner_id = p_winner_id for update of c;
    select x.* into w from fans.contest_winner x where x.winner_id = p_winner_id for update;
    if not found then return 'not_found'; end if;
    if not (w.status in ('drawn', 'lost') or (w.status = 'notified' and p_now >= w.claim_by) or (w.member_id is null and w.status in ('notified', 'claimed'))) then
        return 'locked';
    end if;
    if not fans.contest_pick(w.contest_id, w.prize_id, w.winner_id, p_now) then return 'none'; end if;
    update fans.contest_winner x set status = 'replaced' where x.winner_id = p_winner_id;
    return 'ok';
end $$;

-- The prize went out: the address is deleted. Returns ok, not_allowed or not_found.
create or replace function fans.fn_public_admin_contest_sent(p_actor_id uuid, p_winner_id uuid, p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
begin
    if not fans.fn_public_admin_is_owner(p_actor_id) then return 'not_allowed'; end if;
    update fans.contest_winner w set status = 'sent', sent_at = p_now where w.winner_id = p_winner_id and w.status = 'claimed';
    if not found then return 'not_found'; end if;
    delete from fans.contest_delivery d where d.winner_id = p_winner_id;
    return 'ok';
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig, p.proname like 'fn\_public\_%' as callable
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and (p.proname like 'fn\_public\_contest\_%' or p.proname like 'fn\_public\_admin\_contest\_%'
            or p.proname in ('contest_eligible', 'contest_pick'))
    loop
        execute format('revoke all on function %s from public', f.sig);
        if exists (select from pg_roles where rolname = 'anon') then
            execute format('revoke all on function %s from anon, authenticated', f.sig);
        end if;
        if f.callable and exists (select from pg_roles where rolname = 'kreyol_web') then
            execute format('grant execute on function %s to kreyol_web', f.sig);
        end if;
    end loop;
end $$;

commit;
