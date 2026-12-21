truncate public.tevent_localized, public.tevent, public.tnews_localized, public.tnews, public.tarticlesubcategory_localized,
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

-- Events (the tests' "today" is 2026-12-21)
insert into public.tevent (event_id, site_id, event_status, review_status, event_date_start, event_date_end,
  object_category, event_media, event_media_content, event_action_url, event_instagram_url, event_x_url) values
  (70, 1, 'ac', 'published', '2026-12-28', null, 'show', 'image',
   'https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/kreyolmusic/events/kilti.jpg',
   'https://liveonlineradio.net/radio-kajou', 'https://instagram.com/kreyolmusic', 'javascript:alert(1)'),
  (69, 0, 'ac', 'published', '2026-12-20', '2027-01-06', 'cultural', null, null, null, null, null),
  (65, 1, 'ac', 'published', '2026-12-09', '2026-12-10', 'show', null, null, null, null, null),
  (53, 1, 'ac', 'published', '1953-12-22', null, 'historical', null, null, null, null, null),
  (57, 0, 'PUBLISHED', 'published', '1803-11-18', null, 'historical', null, null, null, null, null),
  (3, 0, 'PUBLISHED', 'pending', '2026-12-30', null, 'historical', null, null, null, null, null),
  (6, 1, 'deleted', 'deleted', '2026-12-25', null, 'show', null, null, null, null, null);
insert into public.tevent_localized (event_id, el_lang, el_title, el_short_description, el_description, el_action_text, is_original_version) values
  (70, 'en', 'Kilti Lakay Show', '<p>Guest:&nbsp;Jimmy Moise, curator.</p>', null, 'LISTEN', true),
  (70, 'fr', 'Émission Kilti Lakay', '<p>Invité : Jimmy Moise, conservateur.</p>', null, 'ÉCOUTER', false),
  (70, 'crs', 'Kilti Lakay', null, null, null, false),
  (69, 'en', 'Makaya season', '<p>Makaya is the celebration of leaves.</p>', '<p>Makaya holds a meaningful place in Haitian Vodou.</p><script>x()</script>', null, true),
  (65, 'en', 'Kilti Lakay Show', 'Earlier show', null, null, true),
  (53, 'en', 'Haiti''s Military Academy at Frères — 1953', 'A school is founded.', null, null, true),
  (57, 'en', 'Battle of Vertières', 'Haiti''s final victory for independence.', null, null, true),
  (57, 'fr', 'Bataille de Vertières', 'La victoire finale.', null, null, false),
  (3, 'en', 'Creole Heritage Month', 'Pending review', null, null, true),
  (6, 'en', 'Deleted show', null, null, null, true);
