truncate public.tsite_localized, public.tshow_episode, public.tshow, public.tlabel, public.ttrackartist, public.ttrack, public.trelease, public.tartistrolelink,
  public.tartistrole_localized, public.tartistrole, public.tartist_localized, public.tartist,
  public.tevent_localized, public.tevent, public.tnews_localized, public.tnews, public.tarticlesubcategory_localized,
  public.tarticlesubcategory, public.tarticlecategory_localized, public.tarticlecategory,
  public.tprofile, public.tsite cascade;

insert into public.tsite (site_id, site_key, site_status, site_name, site_logo_url) values
  (1, 'haiti', 'ac', 'Haiti', 'kreyolmusic/img/flag_haiti.png'),
  (5, 'dominica', 'ac', 'Dominica', 'kreyolmusic/img/flag_dominica.png'),
  (16, 'Louisianecreole', 'ac', 'Louisiana Creole', null),
  (17, 'stmartin', 'ac', 'Saint-Martin ', null),
  (12, 'retired', 'in', 'Retired', null);
update public.tsite set site_languages = '{''ht'',''en'',''es'',''fr'',''pt''}',
  site_logo_hero_url = 'https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/kreyolmusic/img/haiti-hero.jpg'
  where site_id = 1;
update public.tsite set site_languages = '{''acf'',''es'',''en''}', site_logo_hero_url = 'https://evil.example.com/x.jpg',
  site_desc = 'Dominica fallback description.' where site_id = 5;
insert into public.tsite_localized (site_id, sl_lang, sl_title, sl_description) values
  (1, 'en', 'Haiti', 'Haiti is the world''s first independent Black republic.'),
  (1, 'fr', 'Haïti', 'Haïti est la première république noire indépendante du monde.'),
  (16, 'en', 'Louisiana Creole', 'Louisiana Creole culture blends French, African and Spanish roots.'),
  (12, 'en', 'Retired', 'Should not show.');
insert into public.tprofile values ('00000000-0000-0000-0000-000000000001', 'Steeve M2');
-- Contributors: an admin who wrote article 1538, an editor whose only article is pending, a DJ/podcaster
-- whose photo is on another host (shown as initials), and a member (not a contributor).
update public.tprofile set role = 'admin' where id = '00000000-0000-0000-0000-000000000001';
insert into public.tprofile (id, display_name, avatar_url, bio, role, category) values
  ('00000000-0000-0000-0000-000000000002', 'Joël Bertrand',
   'https://fuspgzahuygrmwdrwrts.supabase.co/storage/v1/object/public/avatars/joel.jpg',
   'Journalist covering kompa.' || chr(10) || 'Based in Montréal.', 'contributor', '{journalist}'),
  ('00000000-0000-0000-0000-000000000003', 'DJ Ti Jo', 'https://evil.example.com/x.png', null, 'contributor', '{DJ,podcaster}'),
  ('00000000-0000-0000-0000-000000000004', 'Fan Member', null, 'Just a fan.', 'member', null),
  ('00000000-0000-0000-0000-000000000005', '  ', null, null, 'contributor', null);
-- Admins sign in with Supabase Auth: the owner (Steeve M2) and an editor who may manage news and community.
insert into public.tprofile (id, display_name, role) values ('00000000-0000-0000-0000-000000000006', 'Editor Admin', 'admin');
truncate auth.users, auth.identities, auth.sessions;
insert into auth.users (id, email) values
  ('00000000-0000-0000-0000-000000000001', 'owner@example.com'),
  ('00000000-0000-0000-0000-000000000002', 'joel@example.com'),
  ('00000000-0000-0000-0000-000000000004', 'member@example.com'),
  ('00000000-0000-0000-0000-000000000006', 'editor@example.com');
insert into public.tarticlecategory values (3, 'Creole Culture', 'ac'), (6, 'Creole Cuisine', 'ac'), (2, 'Community', 'in');
insert into public.tarticlecategory_localized (articlecategory_id, cl_lang, cl_title) values
  (3, 'en', 'Creole Culture'), (3, 'fr', 'Culture créole'), (3, 'cn', '克里奥尔文化'),
  (6, 'en', 'Creole Cuisine'), (6, 'fr', 'Cuisine créole'), (2, 'en', 'Community');
-- 46 is active but empty; 7 is inactive; 13 is active under an inactive category.
insert into public.tarticlesubcategory values (4, 3, 'Music & Dance', 'ac'), (46, 3, 'Traditions & Customs', 'ac'),
  (6, 6, 'Recipes', 'ac'), (7, 6, 'Drinks', 'in'), (13, 2, 'News', 'ac');
insert into public.tarticlesubcategory_localized (articlecategory_id, asc_lang, asc_title, articlesubcategory_id) values
  (3, 'en', 'Music & Dance', 4), (3, 'fr', 'Musique et danse', 4), (3, 'cn', '音乐与舞蹈', 4),
  (3, 'en', 'Traditions & Customs', 46), (6, 'en', 'Recipes', 6), (6, 'fr', 'Recettes', 6);

insert into public.tnews values
  (1372, 5, 'published', 'i', 'kreyolmusic/img/dominica-gordon-henderson.jpg', null, 'published', 4, '2026-12-18 06:19:48+00'),
  (1538, 1, 'published', 'i', 'kreyolmusic/img/makaya.jpg', '00000000-0000-0000-0000-000000000001', 'published', 4, '2026-12-20 19:09:48+00'),
  (1600, 1, 'pending', 'i', null, '00000000-0000-0000-0000-000000000002', 'pending', 4, null),
  (1700, 1, 'published', null, null, null, 'published', 6, '2026-11-01 12:00:00+00'),
  (1701, 5, 'published', null, null, null, 'published', 13, '2026-10-01 12:00:00+00');
insert into public.tnews_localized (news_id, nl_lang, nl_title, nl_short_description, nl_description, is_original_text) values
  (1372, 'en', 'Gordon Henderson: The Bandleader Who Helped Invent Cadence-Lypso',
   'Gordon Henderson helped transform Dominican music.', '<h2>Career</h2><p>After performing in Dominica…</p><script>alert(1)</script>', true),
  (1538, 'en', 'Makaya: The Sacred Power of Leaves', 'Makaya is a celebration of spiritual renewal.', '<p>English body</p>', true),
  (1538, 'fr', 'Makaya : Le pouvoir sacré des feuilles', 'Makaya célèbre le renouveau spirituel.', '<p>Texte français</p>', false),
  (1538, 'zh', 'Makaya：树叶的神圣力量', null, '<p>中文</p>', false),
  (1600, 'en', 'Draft article', null, '<p>draft</p>', true),
  (1700, 'fr', 'Poulet aux noix de cajou', 'Une recette haïtienne.', '<p>Recette</p>', true),
  (1701, 'en', 'Community notice', null, '<p>Notice</p>', true);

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

-- Artists. Public = active + collaborating + no staff role.
insert into public.tartistrole (ar_id, ar_status, ar_key, ar_is_staff, ar_title, ar_order) values
  (1, 'active', 'singer', false, 'Singer', 1), (5, 'active', 'band', false, 'Band', 2),
  (6, 'active', E'rapper\n', false, 'Rapper', 3), (14, 'active', 'president ', true, 'Founder & President', 0);
insert into public.tartistrole_localized (arl_lang, arl_title, ar_id) values
  ('fr', 'Chanteur', 1), ('fr', 'Groupe musical', 5), ('zh', '歌手', 1);
insert into public.tartist (artist_id, site_id, artist_name, artist_img_url, artist_type, artist_status, artist_position,
  artist_collaborating, artist_is_solo, artist_spotify_url, artist_youtube_url, artist_instagram_url, artist_website_url, artist_desc) values
  (5, 1, 'DUG G', 'kreyolmusic/artists/dug_g1x1.jpg', 'musician', 'ac', 'Lead Vocal - Rapper', true, true,
   'https://www.lasiasf.ca', 'https://youtube.com', 'https://www.instagram.com/dugg', 'https://www.lasiasf.ca', null),
  (6, 1, 'DIXIE BAND', null, 'band', 'ac', null, true, false, null, null, null, null, null),
  (7, 5, 'Woklo', null, null, 'ac', null, true, true, null, null, null, null, 'Plain text bio.

Second paragraph.'),
  (8, 1, 'Hidden Artist', null, null, 'ac', null, false, true, null, null, null, null, null),
  (3, 0, 'JEFF WAINWRIGHT', null, 'president', 'ac', 'owner', true, false, null, null, null, null, null),
  (9, 1, 'Inactive Artist', null, null, 'in', null, true, true, null, null, null, null, null);
insert into public.tartistrolelink (artist_id, ar_id, arlink_status, arlink_is_primary) values
  (5, 1, 'active', true), (6, 5, 'active', true), (3, 14, 'active', true), (8, 1, 'active', true);
insert into public.tartist_localized (artist_id, al_lang, al_description, is_original_version) values
  (5, 'en', '<p>DUG&nbsp;G&nbsp;was&nbsp;born&nbsp;in&nbsp;Port-de-Paix.</p>', true),
  (5, 'fr', '<p>DUG&nbsp;G&nbsp;est&nbsp;né&nbsp;à&nbsp;Port-de-Paix.</p><script>alert(1)</script>', false);
insert into public.tlabel values
  (1, 1, 'ac', 'Kreyol Music', E'Established in Florida since 1999.\n\nCertificate Of Appreciation 2014\nMiami-Dade County', 'kreyolmusic/img/kreyol_logo.jpeg', 1),
  (3, 1, 'ac', 'Melodie Makers', 'No releases here yet.', null, 2),
  (9, 1, 'in', 'Closed Label', null, null, 3);
insert into public.trelease (release_id, site_id, release_status, release_title, release_date, label_id, release_desc,
  release_cover_url, release_primary_url, release_featuring_start_date, release_featuring_end_date) values
  (127, 1, 'ac', 'Kreyol Music 25th Year Vol 2', '2024-05-01', 1, E'Compilation - Various Artists\nKMCD-77432',
   'kreyolmusic/covers/127.jpg', 'https://youtube.com/playlist?list=OLAK5uy_abc', '2026-11-11', '2027-02-11'),
  (100, 1, 'ac', 'POU 2022', '2022-01-01', 1, null, null, null, '2018-12-15', '2019-03-15'),
  (8, 1, 'ac', 'EDDY FRANCOIS "Koudjay Tribute"', '0007-02-17', 1, null, null, null, null, null),
  (90, 1, 'pe', 'Pending release', '2025-01-01', 1, null, null, null, null, null),
  (200, 1, 'ac', 'Release on a closed label', '2025-01-01', 9, null, null, null, null, null);
insert into public.ttrack (track_id, release_id, site_id, track_title, track_duration_seconds, track_external_platform_url1, track_status) values
  (1160, 127, 1, 'FLANM / Dug G', 235, 'https://youtu.be/nwZRQkga9vE?si=x', 'ac'),
  (1161, 127, 1, 'POU 2022', 3727, 'https://www.youtube.com/watch?v=89ArHGMqHS0&t=3', 'ac'),
  (1001, 100, 1, 'POU 2022 ', 200, null, 'ac'), (1002, 100, 1, '2 LAWON', null, 'https://example.com/x', 'ac'),
  (1003, 90, 1, 'Unreleased song', null, null, 'ac'), (1004, 100, 1, 'Removed song', null, null, 're');
insert into public.ttrackartist (track_id, artist_id, is_featured) values (1161, 5, false), (1001, 5, false), (1002, 5, false), (1003, 5, false),
  (1004, 5, false), (1160, 5, false), (1160, 8, true), (1161, 6, true);

-- Radio shows: one live, one podcast (not radio), one inactive. Host 5 (DUG G) is public; 40 is not.
insert into public.tshow (show_id, site_id, show_status, show_type, show_title, show_desc, show_cover_url, host_artist_id, show_language) values
  (1, 1, 'ac', 'Radio Show', 'Kilti Lakay', 'Kilti Lakay celebrates the culture of Haiti.', 'kreyolmusic/img/kiltilakay.png', 5, ' English'),
  (2, 1, 'ac', 'Podcast', 'Pale Pale', 'A podcast.', null, 5, 'Kreyol'),
  (3, 1, 'in', 'Radio Show', 'Old Show', 'Retired.', null, null, null),
  (4, 5, 'ac', 'radio show', 'Zouk Nights', null, null, 40, null);
-- Events 70 and 65 belong to show 1 (Kilti Lakay). Episodes: two published, one draft.
update public.tevent set object_category_id = 1 where event_id in (70, 65);
insert into public.tshow_episode (episode_id, show_id, site_id, episode_status, episode_title, episode_desc, episode_number,
  season_number, audio_url, video_url, published_at, duration_seconds) values
  (1, 1, 1, 'ac', 'Haitian Flag Day special', 'Guests talk about May 18.', 1, 1, 'https://media.example.org/kilti-1.mp3', null, '2026-05-18 17:30', 3600),
  (2, 1, 1, 'ac', 'With Jimmy Moise', null, 2, 1, null, 'https://www.youtube.com/watch?v=dQw4w9WgXcQ', '2026-12-16 17:30', 1800),
  (3, 1, 1, 'draft', 'Unfinished episode', null, 3, 1, null, null, null, null);

truncate fans.admin_access, fans.admin_log, fans.admin_login_failure restart identity;
insert into fans.admin_access (user_id, sections, is_owner) values
  ('00000000-0000-0000-0000-000000000001', '{}', true),
  ('00000000-0000-0000-0000-000000000006', '{news,community}', false);
