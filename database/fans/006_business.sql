-- Kreyol Music business directory: the marketplace's stores become businesses with a category, a
-- subcategory, a location and the contact details their category uses (a shop has a website, a
-- restaurant a phone, an address and a menu, a hotel a booking link...). Requires 004_market.sql.
-- Additive only: four new tables (with business photos), new columns on fans.store (existing stores become "Shops") and
-- new functions, all in the "fans" schema. Safe to run twice. Rollback: database/fans/006_business.down.sql
--
-- Owner's rules: categories and subcategories are kept here so new ones need no code. The monthly
-- price after the 6 free months is $30 unless fans.business_price sets another for a category, in
-- every country (country_code '') or in one country.

begin;

create table if not exists fans.business_category (
    category_id  integer primary key,
    slug         text not null unique,
    names        jsonb not null,             -- {"en": "Shops", "fr": "Boutiques", ...}; "en" is the fallback
    fields       text[] not null,            -- the contact details it uses, in the order its buttons show
    position     integer not null default 0,
    is_active    boolean not null default true,
    constraint business_category_slug check (slug ~ '^[a-z][a-z0-9-]{1,39}$'),
    constraint business_category_names check (names ? 'en'),
    constraint business_category_fields check (cardinality(fields) > 0
        and fields <@ array['website', 'phone', 'whatsapp', 'email', 'address', 'booking', 'menu']::text[])
);

create table if not exists fans.business_subcategory (
    subcategory_id  integer primary key,
    category_id     integer not null references fans.business_category (category_id) on delete cascade,
    slug            text not null,
    names           jsonb not null,
    position        integer not null default 0,
    is_active       boolean not null default true,
    unique (category_id, slug),
    constraint business_subcategory_slug check (slug ~ '^[a-z][a-z0-9-]{1,39}$'),
    constraint business_subcategory_names check (names ? 'en')
);

create table if not exists fans.business_price (
    category_id          integer not null references fans.business_category (category_id) on delete cascade,
    country_code         text not null default '',   -- '' = every country
    monthly_price_cents  integer not null,
    primary key (category_id, country_code),
    constraint business_price_country check (country_code ~ '^([A-Z]{2})?$'),
    constraint business_price_amount check (monthly_price_cents >= 0)
);

alter table fans.store
    add column if not exists category_id     integer references fans.business_category (category_id),
    add column if not exists subcategory_id  integer references fans.business_subcategory (subcategory_id),
    add column if not exists country_code    text,
    add column if not exists city            text,
    add column if not exists address         text,
    add column if not exists phone           text,
    add column if not exists whatsapp        text,
    add column if not exists email           text,
    add column if not exists booking_url     text,
    add column if not exists menu_url        text,
    add column if not exists video_url       text;
alter table fans.store alter column shop_url drop not null;
alter table fans.store_click add column if not exists action text not null default 'website';

do $$
begin
    if not exists (select from pg_constraint where conname = 'store_business_fields') then
        alter table fans.store add constraint store_business_fields check (
            (country_code is null or country_code ~ '^[A-Z]{2}$')
            and (city is null or length(city) <= 80)
            and (address is null or length(address) <= 200)
            and (phone is null or phone ~ '^\+?[0-9]{6,15}$')
            and (whatsapp is null or whatsapp ~ '^\+?[0-9]{6,15}$')
            and (email is null or (length(email) <= 254 and email ~ '^[^@\s]+@[^@\s]+\.[^@\s]+$'))
            and (booking_url is null or (booking_url ~ '^https://[^\s/$.?#][^\s]*$' and length(booking_url) <= 500))
            and (menu_url is null or (menu_url ~ '^https://[^\s/$.?#][^\s]*$' and length(menu_url) <= 500))
            and (video_url is null or video_url ~ '^https://(www\.youtube\.com/watch\?v=[A-Za-z0-9_-]{11}|vimeo\.com/[0-9]{1,12})$'));
    end if;
end $$;
create index if not exists store_category on fans.store (category_id, subcategory_id);
create index if not exists store_country on fans.store (country_code);

-- Photos shown in a business's gallery (its one video is a YouTube or Vimeo link in fans.store.video_url), in order. Up to 10, 1 MB each (checked by the functions).
create table if not exists fans.store_photo (
    photo_id    bigint generated always as identity primary key,
    store_id    bigint not null references fans.store (store_id) on delete cascade,
    position    integer not null default 0,
    image       bytea not null,
    image_type  text not null,
    created_at  timestamptz not null default now(),
    constraint store_photo_image check (octet_length(image) <= 1048576
        and image_type in ('image/png', 'image/jpeg', 'image/webp'))
);
create index if not exists store_photo_store on fans.store_photo (store_id, position, photo_id);
alter table fans.store_photo enable row level security;
revoke all on fans.store_photo from public, anon, authenticated;

alter table fans.business_category    enable row level security;
alter table fans.business_subcategory enable row level security;
alter table fans.business_price       enable row level security;
revoke all on fans.business_category, fans.business_subcategory, fans.business_price from public, anon, authenticated;

-- ---- Starting categories (kept as they are if already there, so later edits survive a re-run) ----
insert into fans.business_category (category_id, slug, names, fields, position) values
    (1, 'shops', '{"en": "Shops", "fr": "Boutiques", "es": "Tiendas", "pt": "Lojas", "ht": "Boutik", "zh": "商店", "ja": "ショップ"}'::jsonb, array['website', 'phone', 'whatsapp', 'email', 'address']::text[], 0),
    (2, 'food-drink', '{"en": "Food & drink", "fr": "Restauration", "es": "Comida y bebida", "pt": "Comida e bebida", "ht": "Manje ak bwason", "zh": "餐饮", "ja": "飲食"}'::jsonb, array['phone', 'whatsapp', 'address', 'menu', 'booking', 'website']::text[], 10),
    (3, 'music-services', '{"en": "Music services", "fr": "Services musicaux", "es": "Servicios musicales", "pt": "Serviços musicais", "ht": "Sèvis mizik", "zh": "音乐服务", "ja": "音楽サービス"}'::jsonb, array['booking', 'phone', 'whatsapp', 'email', 'website']::text[], 20),
    (4, 'events-venues', '{"en": "Events & venues", "fr": "Événements et salles", "es": "Eventos y locales", "pt": "Eventos e locais", "ht": "Evènman ak sal", "zh": "活动与场地", "ja": "イベント・会場"}'::jsonb, array['website', 'booking', 'phone', 'email', 'address']::text[], 30),
    (5, 'hotels-travel', '{"en": "Hotels & travel", "fr": "Hôtels et voyages", "es": "Hoteles y viajes", "pt": "Hotéis e viagens", "ht": "Otèl ak vwayaj", "zh": "酒店与旅行", "ja": "ホテル・旅行"}'::jsonb, array['booking', 'website', 'phone', 'whatsapp', 'email', 'address']::text[], 40),
    (6, 'beauty-care', '{"en": "Beauty & care", "fr": "Beauté et soins", "es": "Belleza y cuidado", "pt": "Beleza e cuidados", "ht": "Bote ak swen", "zh": "美容护理", "ja": "美容・ケア"}'::jsonb, array['booking', 'phone', 'whatsapp', 'address', 'website']::text[], 50),
    (7, 'professional-services', '{"en": "Professional services", "fr": "Services professionnels", "es": "Servicios profesionales", "pt": "Serviços profissionais", "ht": "Sèvis pwofesyonèl", "zh": "专业服务", "ja": "専門サービス"}'::jsonb, array['website', 'phone', 'email', 'whatsapp', 'address']::text[], 60)
on conflict (category_id) do nothing;

insert into fans.business_subcategory (subcategory_id, category_id, slug, names, position) values
    (101, 1, 'fashion', '{"en": "Fashion & clothing", "fr": "Mode et vêtements", "es": "Moda y ropa", "pt": "Moda e roupas", "ht": "Mòd ak rad", "zh": "时尚服饰", "ja": "ファッション"}'::jsonb, 0),
    (102, 1, 'art-crafts', '{"en": "Art & crafts", "fr": "Art et artisanat", "es": "Arte y artesanía", "pt": "Arte e artesanato", "ht": "Atizay ak atizana", "zh": "艺术与手工艺", "ja": "アート・工芸"}'::jsonb, 10),
    (103, 1, 'music-instruments', '{"en": "Music & instruments", "fr": "Musique et instruments", "es": "Música e instrumentos", "pt": "Música e instrumentos", "ht": "Mizik ak enstriman", "zh": "音乐与乐器", "ja": "音楽・楽器"}'::jsonb, 20),
    (104, 1, 'beauty-products', '{"en": "Beauty products", "fr": "Produits de beauté", "es": "Productos de belleza", "pt": "Produtos de beleza", "ht": "Pwodui bote", "zh": "美容产品", "ja": "美容品"}'::jsonb, 30),
    (105, 1, 'food-products', '{"en": "Food products", "fr": "Produits alimentaires", "es": "Productos alimenticios", "pt": "Produtos alimentícios", "ht": "Pwodui manje", "zh": "食品", "ja": "食品"}'::jsonb, 40),
    (106, 1, 'books-media', '{"en": "Books & media", "fr": "Livres et médias", "es": "Libros y medios", "pt": "Livros e mídia", "ht": "Liv ak medya", "zh": "图书与媒体", "ja": "本・メディア"}'::jsonb, 50),
    (201, 2, 'restaurants', '{"en": "Restaurants", "fr": "Restaurants", "es": "Restaurantes", "pt": "Restaurantes", "ht": "Restoran", "zh": "餐厅", "ja": "レストラン"}'::jsonb, 0),
    (202, 2, 'catering', '{"en": "Catering", "fr": "Traiteur", "es": "Catering", "pt": "Bufê", "ht": "Traitè", "zh": "外烩餐饮", "ja": "ケータリング"}'::jsonb, 10),
    (203, 2, 'bakery', '{"en": "Bakery & pastry", "fr": "Boulangerie et pâtisserie", "es": "Panadería y pastelería", "pt": "Padaria e confeitaria", "ht": "Boulanjri ak patisri", "zh": "面包糕点", "ja": "ベーカリー"}'::jsonb, 20),
    (204, 2, 'bars', '{"en": "Bars & lounges", "fr": "Bars et lounges", "es": "Bares y lounges", "pt": "Bares e lounges", "ht": "Ba ak lounj", "zh": "酒吧", "ja": "バー・ラウンジ"}'::jsonb, 30),
    (205, 2, 'food-trucks', '{"en": "Food trucks", "fr": "Food trucks", "es": "Food trucks", "pt": "Food trucks", "ht": "Kamyon manje", "zh": "餐车", "ja": "フードトラック"}'::jsonb, 40),
    (301, 3, 'studios', '{"en": "Recording studios", "fr": "Studios d''enregistrement", "es": "Estudios de grabación", "pt": "Estúdios de gravação", "ht": "Estidyo anrejistreman", "zh": "录音棚", "ja": "録音スタジオ"}'::jsonb, 0),
    (302, 3, 'djs', '{"en": "DJs", "fr": "DJ", "es": "DJ", "pt": "DJs", "ht": "DJ", "zh": "DJ", "ja": "DJ"}'::jsonb, 10),
    (303, 3, 'bands', '{"en": "Bands & musicians", "fr": "Groupes et musiciens", "es": "Bandas y músicos", "pt": "Bandas e músicos", "ht": "Gwoup ak mizisyen", "zh": "乐队与音乐人", "ja": "バンド・ミュージシャン"}'::jsonb, 20),
    (304, 3, 'sound-lighting', '{"en": "Sound & lighting", "fr": "Son et éclairage", "es": "Sonido e iluminación", "pt": "Som e iluminação", "ht": "Son ak limyè", "zh": "音响灯光", "ja": "音響・照明"}'::jsonb, 30),
    (305, 3, 'music-lessons', '{"en": "Music lessons", "fr": "Cours de musique", "es": "Clases de música", "pt": "Aulas de música", "ht": "Kou mizik", "zh": "音乐课程", "ja": "音楽レッスン"}'::jsonb, 40),
    (401, 4, 'venues', '{"en": "Halls & venues", "fr": "Salles de réception", "es": "Salones y locales", "pt": "Salões e locais", "ht": "Sal resepsyon", "zh": "场地", "ja": "会場"}'::jsonb, 0),
    (402, 4, 'night-clubs', '{"en": "Night clubs", "fr": "Boîtes de nuit", "es": "Discotecas", "pt": "Casas noturnas", "ht": "Bwat de nwit", "zh": "夜店", "ja": "ナイトクラブ"}'::jsonb, 10),
    (403, 4, 'promoters', '{"en": "Promoters", "fr": "Promoteurs", "es": "Promotores", "pt": "Promotores", "ht": "Pwomotè", "zh": "活动策划", "ja": "プロモーター"}'::jsonb, 20),
    (404, 4, 'photo-video', '{"en": "Photo & video", "fr": "Photo et vidéo", "es": "Foto y video", "pt": "Foto e vídeo", "ht": "Foto ak videyo", "zh": "摄影摄像", "ja": "写真・映像"}'::jsonb, 30),
    (405, 4, 'decoration', '{"en": "Decoration", "fr": "Décoration", "es": "Decoración", "pt": "Decoração", "ht": "Dekorasyon", "zh": "布置装饰", "ja": "装飾"}'::jsonb, 40),
    (501, 5, 'hotels', '{"en": "Hotels", "fr": "Hôtels", "es": "Hoteles", "pt": "Hotéis", "ht": "Otèl", "zh": "酒店", "ja": "ホテル"}'::jsonb, 0),
    (502, 5, 'guesthouses-rentals', '{"en": "Guesthouses & rentals", "fr": "Gîtes et locations", "es": "Casas de huéspedes y alquileres", "pt": "Pousadas e aluguéis", "ht": "Kay pou lwe", "zh": "民宿与租房", "ja": "ゲストハウス・貸別荘"}'::jsonb, 10),
    (503, 5, 'travel-agencies', '{"en": "Travel agencies", "fr": "Agences de voyage", "es": "Agencias de viajes", "pt": "Agências de viagem", "ht": "Ajans vwayaj", "zh": "旅行社", "ja": "旅行代理店"}'::jsonb, 20),
    (504, 5, 'tours', '{"en": "Tours & excursions", "fr": "Circuits et excursions", "es": "Tours y excursiones", "pt": "Passeios e excursões", "ht": "Eskisyon", "zh": "观光游览", "ja": "ツアー"}'::jsonb, 30),
    (505, 5, 'transport', '{"en": "Transport", "fr": "Transport", "es": "Transporte", "pt": "Transporte", "ht": "Transpò", "zh": "交通", "ja": "交通"}'::jsonb, 40),
    (601, 6, 'hair-salons', '{"en": "Hair salons", "fr": "Salons de coiffure", "es": "Peluquerías", "pt": "Salões de cabeleireiro", "ht": "Salon kwafi", "zh": "美发沙龙", "ja": "ヘアサロン"}'::jsonb, 0),
    (602, 6, 'barbers', '{"en": "Barbers", "fr": "Barbiers", "es": "Barberías", "pt": "Barbearias", "ht": "Kwafè gason", "zh": "理发店", "ja": "理容室"}'::jsonb, 10),
    (603, 6, 'nails', '{"en": "Nails", "fr": "Ongles", "es": "Uñas", "pt": "Unhas", "ht": "Zong", "zh": "美甲", "ja": "ネイル"}'::jsonb, 20),
    (604, 6, 'spas', '{"en": "Spas & massage", "fr": "Spas et massages", "es": "Spas y masajes", "pt": "Spas e massagens", "ht": "Spa ak masaj", "zh": "水疗按摩", "ja": "スパ・マッサージ"}'::jsonb, 30),
    (605, 6, 'make-up', '{"en": "Make-up", "fr": "Maquillage", "es": "Maquillaje", "pt": "Maquiagem", "ht": "Makiyaj", "zh": "化妆", "ja": "メイク"}'::jsonb, 40),
    (701, 7, 'tax-accounting', '{"en": "Tax & accounting", "fr": "Impôts et comptabilité", "es": "Impuestos y contabilidad", "pt": "Impostos e contabilidade", "ht": "Taks ak kontablite", "zh": "税务会计", "ja": "税務・会計"}'::jsonb, 0),
    (702, 7, 'legal-immigration', '{"en": "Legal & immigration", "fr": "Juridique et immigration", "es": "Legal e inmigración", "pt": "Jurídico e imigração", "ht": "Legal ak imigrasyon", "zh": "法律与移民", "ja": "法律・移民"}'::jsonb, 10),
    (703, 7, 'money-transfer', '{"en": "Money transfer", "fr": "Transfert d''argent", "es": "Envío de dinero", "pt": "Transferência de dinheiro", "ht": "Transfè lajan", "zh": "汇款", "ja": "送金"}'::jsonb, 20),
    (704, 7, 'real-estate', '{"en": "Real estate", "fr": "Immobilier", "es": "Bienes raíces", "pt": "Imóveis", "ht": "Imobilye", "zh": "房地产", "ja": "不動産"}'::jsonb, 30),
    (705, 7, 'shipping', '{"en": "Shipping & delivery", "fr": "Expédition et livraison", "es": "Envíos y entregas", "pt": "Envio e entrega", "ht": "Anvwa ak livrezon", "zh": "物流快递", "ja": "配送"}'::jsonb, 40),
    (706, 7, 'education', '{"en": "Education & tutoring", "fr": "Éducation et cours", "es": "Educación y tutorías", "pt": "Educação e aulas", "ht": "Edikasyon ak leson patikilye", "zh": "教育辅导", "ja": "教育・家庭教師"}'::jsonb, 50),
    (707, 7, 'health', '{"en": "Health", "fr": "Santé", "es": "Salud", "pt": "Saúde", "ht": "Sante", "zh": "健康", "ja": "健康"}'::jsonb, 60),
    (708, 7, 'web-tech', '{"en": "Web & tech", "fr": "Web et informatique", "es": "Web y tecnología", "pt": "Web e tecnologia", "ht": "Entènèt ak teknoloji", "zh": "网络与科技", "ja": "Web・IT"}'::jsonb, 70)
on conflict (subcategory_id) do nothing;

-- Stores listed before categories existed are shops.
update fans.store set category_id = 1 where category_id is null;

-- ---- Functions --------------------------------------------------------------------------------

-- Active categories, in order.
create or replace function fans.fn_public_market_category_list()
returns table (category_id integer, slug text, names jsonb, fields text[])
language sql stable security definer set search_path = '' as $$
    select c.category_id, c.slug, c.names, c.fields from fans.business_category c
    where c.is_active order by c.position, c.category_id;
$$;

-- Active subcategories of active categories, in order.
create or replace function fans.fn_public_market_subcategory_list()
returns table (subcategory_id integer, category_id integer, slug text, names jsonb)
language sql stable security definer set search_path = '' as $$
    select s.subcategory_id, s.category_id, s.slug, s.names
    from fans.business_subcategory s join fans.business_category c on c.category_id = s.category_id
    where s.is_active and c.is_active order by c.position, s.position, s.subcategory_id;
$$;

-- The monthly price for a category in a country: that country's price, else the category's, else $30.
create or replace function fans.fn_public_market_price(p_category_id integer, p_country_code text)
returns integer language sql stable security definer set search_path = '' as $$
    select coalesce(
        (select p.monthly_price_cents from fans.business_price p
         where p.category_id = p_category_id and p.country_code = coalesce(p_country_code, '')),
        (select p.monthly_price_cents from fans.business_price p
         where p.category_id = p_category_id and p.country_code = ''),
        3000);
$$;

-- Listed businesses, newest first, with the total for paging. Every filter is optional:
-- culture (that culture plus the all-cultures ones), category, subcategory, country, and words found
-- in the name, short description, description or city.
create or replace function fans.fn_public_market_business_search(p_site_id integer, p_category_id integer,
    p_subcategory_id integer, p_country_code text, p_pattern text, p_now timestamptz, p_limit integer, p_offset integer)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz,
    category_id integer, subcategory_id integer, country_code text, city text, total_count bigint)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at,
           s.category_id, s.subcategory_id, s.country_code, s.city, count(*) over ()
    from fans.store s
    where fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
      and (p_category_id is null or s.category_id = p_category_id)
      and (p_subcategory_id is null or s.subcategory_id = p_subcategory_id)
      and (p_country_code is null or s.country_code = p_country_code)
      and (coalesce(p_pattern, '') = '' or s.name ilike p_pattern or s.tagline ilike p_pattern
           or s.description ilike p_pattern or s.city ilike p_pattern)
    order by s.approved_at desc, s.store_id desc
    limit greatest(least(p_limit, 200), 0) offset greatest(p_offset, 0);
$$;

-- One listed business chosen at random for the "Partner business" banner.
create or replace function fans.fn_public_market_business_featured(p_site_id integer, p_now timestamptz)
returns table (store_id bigint, site_id integer, name text, tagline text, has_logo boolean, updated_at timestamptz,
    category_id integer, subcategory_id integer, country_code text, city text, total_count bigint)
language sql volatile security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.logo is not null, s.updated_at,
           s.category_id, s.subcategory_id, s.country_code, s.city, 1::bigint
    from fans.store s
    where fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now)
      and (p_site_id is null or s.site_id in (0, p_site_id))
    order by random() limit 1;
$$;

-- One business with everything about it. The app shows it to the public only when is_listed, and to
-- its owner and admins always.
create or replace function fans.fn_public_market_business_item(p_store_id bigint, p_now timestamptz)
returns table (store_id bigint, member_id uuid, site_id integer, name text, tagline text, description text,
    shop_url text, has_logo boolean, status text, monthly_price_cents integer, created_at timestamptz,
    updated_at timestamptz, approved_at timestamptz, trial_ends_at timestamptz, paid_until timestamptz,
    is_listed boolean, click_count bigint, category_id integer, subcategory_id integer, country_code text,
    city text, address text, phone text, whatsapp text, email text, booking_url text, menu_url text, video_url text)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.member_id, s.site_id, s.name, s.tagline, s.description, s.shop_url, s.logo is not null,
           s.status, s.monthly_price_cents, s.created_at, s.updated_at, s.approved_at, s.trial_ends_at, s.paid_until,
           fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now),
           (select count(*) from fans.store_click c where c.store_id = s.store_id),
           s.category_id, s.subcategory_id, s.country_code, s.city, s.address, s.phone, s.whatsapp, s.email,
           s.booking_url, s.menu_url, s.video_url
    from fans.store s where s.store_id = p_store_id;
$$;

-- An owner's businesses, newest first.
create or replace function fans.fn_public_market_business_mine(p_member_id uuid, p_now timestamptz)
returns table (store_id bigint, member_id uuid, site_id integer, name text, tagline text, description text,
    shop_url text, has_logo boolean, status text, monthly_price_cents integer, created_at timestamptz,
    updated_at timestamptz, approved_at timestamptz, trial_ends_at timestamptz, paid_until timestamptz,
    is_listed boolean, click_count bigint, category_id integer, subcategory_id integer, country_code text,
    city text, address text, phone text, whatsapp text, email text, booking_url text, menu_url text, video_url text)
language sql stable security definer set search_path = '' as $$
    select i.* from fans.store s, fans.fn_public_market_business_item(s.store_id, p_now) i
    where s.member_id = p_member_id order by s.store_id desc;
$$;

-- Creates a business (p_store_id null) or updates one the member owns. The subcategory must belong to
-- the category. The monthly price is set from the category and country while the business still waits
-- for approval. p_logo null keeps the logo; p_remove_logo clears it. Returns the id, or null when the
-- member doesn't own it or the category is unknown.
create or replace function fans.fn_public_market_business_save(p_store_id bigint, p_member_id uuid, p_site_id integer,
    p_category_id integer, p_subcategory_id integer, p_name text, p_tagline text, p_description text,
    p_country_code text, p_city text, p_address text, p_shop_url text, p_phone text, p_whatsapp text, p_email text,
    p_booking_url text, p_menu_url text, p_video_url text, p_logo bytea, p_logo_type text, p_remove_logo boolean, p_now timestamptz)
returns bigint language plpgsql security definer set search_path = '' as $$
declare v_id bigint;
begin
    if not exists (select 1 from fans.business_category c where c.category_id = p_category_id and c.is_active) then
        return null;
    end if;
    if p_subcategory_id is not null and not exists (select 1 from fans.business_subcategory s
        where s.subcategory_id = p_subcategory_id and s.category_id = p_category_id and s.is_active) then
        return null;
    end if;
    if p_store_id is null then
        insert into fans.store (member_id, site_id, category_id, subcategory_id, name, tagline, description, country_code,
            city, address, shop_url, phone, whatsapp, email, booking_url, menu_url, video_url, logo, logo_type, monthly_price_cents,
            created_at, updated_at)
        values (p_member_id, p_site_id, p_category_id, p_subcategory_id, p_name, p_tagline, p_description, p_country_code,
            p_city, p_address, p_shop_url, p_phone, p_whatsapp, p_email, p_booking_url, p_menu_url, p_video_url, p_logo, p_logo_type,
            fans.fn_public_market_price(p_category_id, p_country_code), p_now, p_now)
        returning store_id into v_id;
    else
        update fans.store set site_id = p_site_id, category_id = p_category_id, subcategory_id = p_subcategory_id,
            name = p_name, tagline = p_tagline, description = p_description, country_code = p_country_code,
            city = p_city, address = p_address, shop_url = p_shop_url, phone = p_phone, whatsapp = p_whatsapp,
            email = p_email, booking_url = p_booking_url, menu_url = p_menu_url, video_url = p_video_url,
            monthly_price_cents = case when status = 'pending'
                then fans.fn_public_market_price(p_category_id, p_country_code) else monthly_price_cents end,
            logo = case when p_logo is not null then p_logo when p_remove_logo then null else logo end,
            logo_type = case when p_logo is not null then p_logo_type when p_remove_logo then null else logo_type end,
            updated_at = p_now
        where store_id = p_store_id and member_id = p_member_id
        returning store_id into v_id;
    end if;
    return v_id;
end $$;

-- Counts a visitor using one of a listed business's buttons and returns that detail (website link,
-- phone number, address...), or null when it isn't listed, its category doesn't use it, or it is empty.
create or replace function fans.fn_public_market_business_go(p_store_id bigint, p_action text, p_lang text,
    p_now timestamptz)
returns text language plpgsql security definer set search_path = '' as $$
declare v text;
begin
    select case p_action
               when 'website' then s.shop_url when 'phone' then s.phone when 'whatsapp' then s.whatsapp
               when 'email' then s.email when 'booking' then s.booking_url when 'menu' then s.menu_url
               when 'address' then concat_ws(', ', s.address, s.city, s.country_code)
           end
    into v
    from fans.store s join fans.business_category c on c.category_id = s.category_id
    where s.store_id = p_store_id and p_action = any (c.fields)
      and fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now);
    if v is not null and v <> '' then
        insert into fans.store_click (store_id, lang, action, clicked_at) values (p_store_id, p_lang, p_action, p_now);
        return v;
    end if;
    return null;
end $$;

-- Businesses for the admins' list, with category, location, price and the owner's name and email.
create or replace function fans.fn_public_market_business_moderation_list(p_status text, p_now timestamptz, p_limit integer)
returns table (store_id bigint, site_id integer, name text, tagline text, shop_url text, has_logo boolean,
    status text, created_at timestamptz, trial_ends_at timestamptz, paid_until timestamptz, is_listed boolean,
    click_count bigint, owner_name text, owner_email text, category_id integer, subcategory_id integer,
    country_code text, city text, monthly_price_cents integer)
language sql stable security definer set search_path = '' as $$
    select s.store_id, s.site_id, s.name, s.tagline, s.shop_url, s.logo is not null, s.status, s.created_at,
           s.trial_ends_at, s.paid_until, fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now),
           (select count(*) from fans.store_click c where c.store_id = s.store_id), m.display_name, m.email,
           s.category_id, s.subcategory_id, s.country_code, s.city, s.monthly_price_cents
    from fans.store s join fans.member m on m.member_id = s.member_id
    where s.status = p_status
    order by s.created_at desc limit greatest(least(p_limit, 500), 0);
$$;

-- A business's photos, in gallery order (without the image bytes).
create or replace function fans.fn_public_market_photo_list(p_store_id bigint)
returns table (photo_id bigint, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select p.photo_id, p.created_at from fans.store_photo p
    where p.store_id = p_store_id order by p.position, p.photo_id;
$$;

-- One photo's image, only while its business is listed, or for its owner (p_member_id) and admins
-- (the app passes p_any = true for them).
create or replace function fans.fn_public_market_photo_image(p_photo_id bigint, p_member_id uuid, p_any boolean, p_now timestamptz)
returns table (image bytea, image_type text, created_at timestamptz)
language sql stable security definer set search_path = '' as $$
    select p.image, p.image_type, p.created_at
    from fans.store_photo p join fans.store s on s.store_id = p.store_id
    where p.photo_id = p_photo_id
      and (p_any or s.member_id = p_member_id
           or fans.fn_public_market_is_listed(s.status, s.trial_ends_at, s.paid_until, p_now));
$$;

-- Adds a photo to a business the member owns, at the end of the gallery. Returns its id, or null
-- when the member doesn't own the business or it already has 10 photos.
create or replace function fans.fn_public_market_photo_add(p_store_id bigint, p_member_id uuid, p_image bytea,
    p_image_type text, p_now timestamptz)
returns bigint language plpgsql security definer set search_path = '' as $$
declare v_id bigint;
begin
    if not exists (select 1 from fans.store s where s.store_id = p_store_id and s.member_id = p_member_id) then
        return null;
    end if;
    perform 1 from fans.store s where s.store_id = p_store_id for update;
    if (select count(*) from fans.store_photo p where p.store_id = p_store_id) >= 10 then
        return null;
    end if;
    insert into fans.store_photo (store_id, position, image, image_type, created_at)
    values (p_store_id, coalesce((select max(p.position) + 1 from fans.store_photo p where p.store_id = p_store_id), 0),
            p_image, p_image_type, p_now)
    returning photo_id into v_id;
    update fans.store set updated_at = p_now where store_id = p_store_id;
    return v_id;
end $$;

-- Removes a photo from a business the member owns. True when it was removed.
create or replace function fans.fn_public_market_photo_delete(p_photo_id bigint, p_member_id uuid)
returns boolean language plpgsql security definer set search_path = '' as $$
declare n integer;
begin
    delete from fans.store_photo p using fans.store s
    where p.photo_id = p_photo_id and s.store_id = p.store_id and s.member_id = p_member_id;
    get diagnostics n = row_count;
    return n = 1;
end $$;

-- ---- Who may call them ---------------------------------------------------------------------------
do $$
declare f record;
begin
    for f in
        select p.oid::regprocedure as sig
        from pg_proc p join pg_namespace n on n.oid = p.pronamespace
        where n.nspname = 'fans' and p.proname like 'fn\_public\_market\_%'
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
