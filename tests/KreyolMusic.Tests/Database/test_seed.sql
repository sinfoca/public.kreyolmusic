truncate public.tnews_localized, public.tnews, public.tarticlesubcategory_localized,
  public.tarticlesubcategory, public.tarticlecategory_localized, public.tarticlecategory,
  public.tprofile, public.tsite cascade;

insert into public.tsite (site_id, site_key, site_status, site_name, site_logo_url) values
  (1, 'haiti', 'ac', 'Haiti', 'kreyolmusic/img/flag_haiti.png'),
  (5, 'dominica', 'ac', 'Dominica', 'kreyolmusic/img/flag_dominica.png'),
  (16, 'Louisianecreole', 'ac', 'Louisiana Creole', null),
  (17, 'stmartin', 'ac', 'Saint-Martin ', null),
  (12, 'retired', 'in', 'Retired', null);
insert into public.tprofile values ('00000000-0000-0000-0000-000000000001', 'Steeve M2');
insert into public.tarticlecategory values (3, 'Creole Culture', 'ac');
insert into public.tarticlecategory_localized (articlecategory_id, cl_lang, cl_title) values
  (3, 'en', 'Creole Culture'), (3, 'fr', 'Culture créole');
insert into public.tarticlesubcategory values (4, 3, 'Music & Dance', 'ac');
insert into public.tarticlesubcategory_localized (articlecategory_id, asc_lang, asc_title, articlesubcategory_id) values
  (3, 'en', 'Music & Dance', 4), (3, 'fr', 'Musique et danse', 4);

insert into public.tnews values
  (1372, 5, 'published', 'i', 'kreyolmusic/img/dominica-gordon-henderson.jpg', null, 'published', 4, '2026-12-18 06:19:48+00'),
  (1538, 1, 'published', 'i', 'kreyolmusic/img/makaya.jpg', '00000000-0000-0000-0000-000000000001', 'published', 4, '2026-12-20 19:09:48+00'),
  (1600, 1, 'pending', 'i', null, null, 'pending', 4, null);
insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_short_description, nl_description, is_original_text) values
  (1372, 'en', 'Gordon Henderson: The Bandleader Who Helped Invent Cadence-Lypso',
   'Gordon Henderson helped transform Dominican music.', '<h2>Career</h2><p>After performing in Dominica…</p><script>alert(1)</script>', true),
  (1538, 'en', 'Makaya: The Sacred Power of Leaves', 'Makaya is a celebration of spiritual renewal.', '<p>English body</p>', true),
  (1538, 'fr', 'Makaya : Le pouvoir sacré des feuilles', 'Makaya célèbre le renouveau spirituel.', '<p>Texte français</p>', false),
  (1538, 'zh', 'Makaya：树叶的神圣力量', null, '<p>中文</p>', false),
  (1600, 'en', 'Draft article', null, '<p>draft</p>', true);
