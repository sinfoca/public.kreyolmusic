# Kreyol Music — public site

The public website for [kreyolmusic.com](https://kreyolmusic.com), rebuilt on ASP.NET Core 10 (Razor Pages)
hosted on Azure App Service (Linux). It reads content from the existing Kreyol Music PostgreSQL database (Supabase-hosted)
and adds a fan portal with its own passwordless sign-in.

This first slice contains:

- Language and culture routing, with one precise, shareable URL per page
- Home, culture home and article pages, with full social previews (Open Graph, Twitter cards, JSON-LD, hreflang)
- The fan portal: sign in with an emailed 6-digit code, join, account page, sign out
- Fan comments and emoji reactions on articles, a community page for fan threads, and a moderation
  page where admins activate or deactivate every post
- Security headers, rate limiting, and automated tests

## Look and feel

The styles in `src/KreyolMusic.Web/wwwroot/css/site.css` use the same tokens as the live
kreyolmusic.com (`--color-primary`, `--space-4`, …), documented in the Kreyol Music design system.
Fonts (Familjen Grotesk, Noto Sans) are self-hosted in `wwwroot/fonts` under the SIL Open Font License,
so pages make no third-party requests.

## Layout

```
src/KreyolMusic.Core     Routing rules, content queries, fan sign-in logic, email sending
src/KreyolMusic.Web      Razor Pages site, middleware, authentication handler
tests/KreyolMusic.Tests  Unit tests and integration tests (integration tests need a throwaway Postgres)
database/public          fn_public_ read functions for the public site (schema "public")
database/fans            Fan portal tables and their fn_public_fan_ / fn_public_social_ functions (schema "fans")
deploy                   example Azure app settings (no real values)
.github/workflows        tests every pull request; deploys main to Azure App Service
docs                     Translation notes
```

## URL scheme

The main site is the global site (site_id 0) and has no number in its URLs. Each culture
(site_id 1 and up) lives under its own number.

| Page | URL |
|---|---|
| Global home | `/{lang}` e.g. `/fr` |
| Culture home | `/{siteId}/{lang}` e.g. `/16/en` |
| All news | `/{lang}/news`, one culture: `/{siteId}/{lang}/news` |
| News by category | `/{lang}/news/category/{categoryId}` or `/{siteId}/{lang}/news/category/{categoryId}` |
| News by subcategory | `…/news/category/{categoryId}/subcategory/{subcategoryId}` e.g. `/1/fr/news/category/3/subcategory/4` |
| Artists | `/{lang}/artists`, one culture: `/{siteId}/{lang}/artists`, by type: `…/artists/type/{roleId}` |
| Artist | `/{lang}/artists/{id}/{slug}` e.g. `/en/artists/5/dug-g` |
| Music | `/{lang}/music` |
| Label | `/{lang}/music/labels/{id}/{slug}` e.g. `/en/music/labels/1/kreyol-music` |
| Release | `/{lang}/music/releases/{id}/{slug}`, a track: `?track={n}` (opens the release and plays track n) |
| Contests | `/{lang}/contests`, one: `/{lang}/contests/{id}/{slug}`, its rules: `/{lang}/contests/{id}/rules`; a winner's prize: `/{lang}/account/prizes/{id}` |
| Playlists by fans | `/{lang}/playlists`, one: `/{lang}/playlists/{id}/{slug}`, `?track={n}` plays from song n; a fan's own: `/{lang}/account/playlists` |
| Article | `/{lang}/news/{id}/{slug}` e.g. `/fr/news/1538/makaya-le-pouvoir-sacre-des-feuilles` |
| Fan sign-in | `/{lang}/sign-in`, then `/{lang}/sign-in/verify` |
| Fan join / account | `/{lang}/join`, `/{lang}/account` |
| Events | `/{lang}/events`, culture: `/{siteId}/{lang}/events`, narrowed: `?kind=show&when=week` |
| Follow a culture (form post) | `/{siteId}/{lang}/follow` |
| Emails a fan gets | `/{lang}/account/emails`; unsubscribe: `/{lang}/email/stop/{key}/{alerts, weekly or replies}` |
| Event | `/{lang}/events/{id}/{slug}` e.g. `/en/events/67/kilti-lakay-show` |
| "I'm going" (form post) | `/{lang}/events/{id}/going` |
| Community (fan threads) | `/{lang}/community`, by topic and culture: `?topic=food&culture=1`, thread: `/{lang}/community/{id}/{slug}` |
| Fan page | `/{lang}/fans/{id}/{slug}`, its settings: `/{lang}/account/page` |
| Notifications | `/{lang}/account/notifications` |
| Report a post or a fan | `/{lang}/report/{comment, thread or fan}/{id}` |
| Daily culture quiz | `/{lang}/quiz` |
| Review or report a business (signed in) | `/{lang}/marketplace/{id}/review/new`, `/{lang}/marketplace/{id}/report/new` |
| Ask for the badge, answer reviews (owners) | `/{lang}/account/stores/{id}/verify`, `/{lang}/account/stores/{id}/reviews` |
| Moderation (admins only) | `/{lang}/moderation` |
| Search | `/{lang}/search?q=…` e.g. `/en/search?q=kompa` |
| Radio | `/{lang}/radio`, pop-out player: `/{lang}/radio/player` |
| Links for the social profiles | `/{lang}/links` (`/links` picks the visitor's language) |
| Radio app | `/app`: opens the App Store or Google Play depending on the phone, or the radio page |
| About | `/{lang}/about` (old `/connect`) |
| Privacy policy | `/{lang}/privacy-policy` (also `/privacy-policy`); one file per language in `Pages/Legal/Privacy`. A lawyer approved the English and French. When the site collects something new, update all seven and `legal.privacy.updated` |
| Terms of use, user agreements | `/{lang}/terms-of-use`, `/{lang}/user-agreements` (old `/terms-of-use`, `/user-agreements`); the texts are the `legal.*` labels |
| Shows | `/{lang}/shows`, culture: `/{siteId}/{lang}/shows`, one show: `/{lang}/shows/{id}/{slug}` (old `/show`, `/podcasters`, `/show/{id}`) |
| Cultures | `/{lang}/cultures`, every culture with its description, languages and counts (old `/cultures`) |
| Contributors | `/{lang}/contributors`, by type: `?type=journalist`, `dj`, `podcaster` or `musician`, one profile: `/{lang}/contributors/{profile id}/{slug}` (old `/contributors`, `/contributors/{id}`) |

`lang` is one of `en ht fr es pt zh ja`. Rules applied to every request:

- `/` redirects (302) to the visitor's language, from the `lang_current` cookie or the browser's Accept-Language.
- `/0/{lang}/…` redirects (301) to `/{lang}/…`. Upper-case paths and trailing slashes redirect to the clean form.
- An article URL with a wrong or missing slug redirects (301) to the canonical one, so `/en/news/1538` always works.
- News lists page with `?page=2` and search with `?q=`. A subcategory under the wrong category redirects (301) to the right one; unknown or inactive cultures, categories and subcategories are a 404. Query filters such as `/en/news?culture=1&category=3` redirect to the path form.
- The artist directory shows public artists only: active, marked as collaborating, and without a staff role. Platform links show only when they point at a real page on that platform, so placeholder links stay hidden. `/artists?type=band&site=6` and `/artists/{id}` redirect to the new addresses.
- `/sitemap.xml` is an index of `/sitemaps/{pages|articles|events|artists}-{n}.xml` (10,000 URLs per file) and `/news-sitemap.xml` (Google News: the last two days). Every URL lists its translations with `xhtml:link`; only translated languages are listed for articles and events. Built from the database and cached for an hour. robots.txt points at it.
- Music shows active releases on active labels, and active tracks numbered in order. "Now featuring" uses each release's featuring dates. Old `/music?label=&release=&track=` links (track ids) redirect to the new addresses (track numbers).
- Old URLs `/news/{id}`, `/events/{id}` and `/cultures/{key}` redirect (301) to the new ones.
- Search looks through artists (name), music (release title, track titles, credited artists), events and
  stories (title and summary in the page language, else the original), showing a few of each with a link to the
  full list. It needs 2 letters, is never indexed, and `/search?q=` without a language redirects (302).
- The Music, label and artist search boxes list artists, songs and albums while someone types (`/{lang}/music/suggest?q=`,
  answered from the `SongCatalog` cache of ten minutes). When nothing is written as typed they, and the results pages, show the
  closest spellings. For newcomers, Music offers songs to try and Artists a few artists to hear: another mix every day, `?mix=1`, `2`… for more.
- The site, article and event search boxes work the same way (`/{lang}/search/suggest?q=&in=news|events&site=`, answered from the `StoryCatalog`
  cache of ten minutes per language, so a new article can take that long to be suggested). Accents don't matter, words may be spread over title,
  culture, topic and summary, and the closest spellings show when nothing is written as typed. An empty article or event box offers topics
  (those with the most articles), coming events and cultures; the search page shows them on the page itself.
- Events narrow by `?kind=show|event|cultural|historical` and `?when=week|month|past`, or search with `?q=`; those lists are not indexed.
- Radio plays the station's Shoutcast stream (`Radio:StreamUrl`). "Now playing" comes from the stream
  server's status page (`Radio:StatusUrl`), read by the app and cached for 15 seconds at
  `/api/radio/now-playing`. Pages are server-rendered, so leaving a page stops the sound; the pop-out
  player window keeps playing while the visitor browses. Edge 159 never starts the live MP3 by itself, so when the browser's own
  player fails or hangs for 5 seconds `radio.js` fetches the stream and feeds it to the player (MediaSource). That needs the
  stream server's `Access-Control-Allow-Origin: *` and its address in the CSP's `connect-src`. Radio shows are active `tshow` rows of type "Radio Show".
- About: the founder (`About:FounderArtistId`) has a section of their own; the team is every other active artist with a
  staff role, in role order. The timeline combines the labels and awards in `AboutContent` with the 65 past shows in
  `AboutShows`, grouped by year. The photo archive is the published articles of news subcategory 31
  (`About:ArchiveSubcategoryId`) that have an image, each photo opening its article; `About:FeaturedPhotoIds` show
  first and the rest sit behind "Show all". `/connect` and `/about` redirect (302).
- Contributors: `tprofile` rows with role `contributor` or `admin` and a display name (as on the live site). Only the name, photo, bio and types are shown; a profile lists its published articles (`tnews.author_id`), and article bylines link to it.
- Shows: active `tshow` rows (radio shows and podcasts). A show page lists its published `tshow_episode` rows
  (YouTube embed or audio player), its host (linked only when the profile is public) and its events
  (`tevent.object_category = 'show'`). Episode audio can come from any https host, so the CSP has `media-src 'self' blob: https:`.
- `zh` and `ja` article URLs use the English slug.
- A missing translation shows the original text with a notice; its canonical URL points to the original language.

## Ads (Google AdSense)

Ads show only on article pages: one after an article of about 200 words (1,200 characters) or more, and a second in the middle
of one of about 600 words (3,500). `AdPlanner` decides; every other page has none. Leave **Auto ads off** in AdSense, or
Google adds its own on top of these.

- Never on Kreyòl pages: [AdSense doesn't support Haitian Creole](https://support.google.com/adsense/answer/9727), and ads beside
  an unsupported language break its policies. Never on an automatic translation either.
- `/ads.txt` is always served, for `Ads:PublisherId`. The ids of the two *display* ad units are in `appsettings.json` (no id, no
  ad there). `Ads__Enabled=true` in Azure shows the ads, and `false` takes every one away at once.
- Ads are not personalized unless `Ads__Personalized=true`. They still use cookies, so before switching ads on: publish the
  privacy policy, and turn on Google's consent message for Europe, the UK and Switzerland in AdSense (Privacy & messaging).
- No ads, and no request to Google, for visitors whose computer looks set up in Quebec (time zone or Canadian French, `ads.js`).
  Its privacy law may require consent first, and Google's message only covers Europe. Ontario shares the time zone, so it gets none
  either. It misses computers in Quebec set up as American.
- A page with ads has its own Content-Security-Policy, with a one-time code that `ScriptNonceTagHelper` puts on our script tags.
- Outside production the ads are tests (`data-adtest`). Never click real ads on the site: Google closes accounts for it.

## Running locally

Requires the .NET 10 SDK and PostgreSQL.

```bash
export ConnectionStrings__Kreyol="Host=localhost;Database=kreyol;Username=...;Password=..."
export Fans__SigningKey="$(openssl rand -base64 32)"
export Fans__CodePepper="$(openssl rand -base64 32)"
dotnet run --project src/KreyolMusic.Web
```

In Development, if `Resend__ApiKey` is not set, sign-in emails are written to the console log
instead of being sent, so you can read the code there.

## Configuration and secrets

**Never put secrets in `appsettings.json` or anywhere in this repository. It is public.**
Set them as environment variables (double underscore = section separator):

| Variable | What it is |
|---|---|
| `ConnectionStrings__Kreyol` | PostgreSQL connection string (use the restricted `kreyol_web` role in production) |
| `Fans__SigningKey` | Base64, at least 32 bytes. Signs the fans' access tokens. `openssl rand -base64 32` |
| `Fans__CodePepper` | Base64, at least 32 bytes. Mixed into login-code hashes. `openssl rand -base64 32` |
| `Resend__ApiKey` | Resend API key (send-only is enough) for the sign-in emails |
| `Supabase__PublishableKey` | Supabase publishable (anon) key, for the admin portal's password check. Without it, admin sign-in says it is unavailable |
| `Ai__DeepSeek__ApiKey` | DeepSeek API key, for automatic translation. Without it nothing is translated |
| `Stripe__SecretKey`, `Stripe__WebhookSecret` | Stripe keys, for buying credit packs. Without them packs are not offered |
| `DataProtection__KeysPath` | Folder where ASP.NET keeps its anti-forgery keys, so they survive restarts |

Changing `Fans__SigningKey` signs every fan out of their current 15-minute token (they are silently
renewed from their refresh token). Changing `Fans__CodePepper` only invalidates codes in flight.

## Admin portal (/admin)

Admins sign in with the email and password of their account on the current kreyolmusic.com admin
(Supabase Auth, checked through `Supabase__Url` and `Supabase__PublishableKey`). Any profile whose
`public.tprofile.role` is `admin` may sign in; the Supabase session is signed out right away. The password alone opens
nothing: every admin also enters a code from an authenticator app, and one who has none sets it up before any admin page
opens. Then this site keeps its own 8-hour cookie (`km_admin`, path `/admin`, HttpOnly, SameSite=Strict).

What each admin may manage (music, artists, events, news, community, business) and who is an owner lives in
`fans.admin_access` (`database/fans/012_admin.sql`). Owners manage every section, the Team page and the
activity log. Five wrong passwords lock an email for 15 minutes. Every sign-in and action is written to
`fans.admin_log`. The role and access are read again on every page, so removing someone applies at once.

How the pages are arranged (`Infrastructure/AdminNav.cs` holds the menu, and shows each admin only their sections):

- **Home** (`/admin`): what waits for an answer, this week's figures and what is coming up. Every count is at `/admin/figures`.
- **To do** (`/admin/todo`): fan posts, events, articles, music, artists, business listings and contest winners that wait for a
  decision, in one list (`Infrastructure/AdminQueue.cs`, at most 50 of each kind). Answering one opens the next.
- **Content, Fans and Business**: the menu shows how many items wait in each section.
- **Settings** (owners): Team (`/admin/admins`), moderators, emails to fans, credits, translations and the activity log.
- **Search** (`/admin/search`): articles, events, releases, artists and fans, within the admin's sections.
- On a phone, Home, To do, Create and Menu (`/admin/menu`) are in a bar at the bottom.

Accounts and two-factor (`database/fans/037_admin_security.sql`, run it before deploying the site version that uses it):

- **Add an admin**: an owner sends an invitation from `/admin/admins` with the sections to give. The link works once, for 7 days.
  Accepting it makes a Supabase account, or makes an existing one an admin with the password it has.
- **Forgot password**: `/admin/forgot-password` emails a link that works once, for 30 minutes. It ends the admin's sessions and
  never removes the second step. The page answers the same whether or not the email is an admin's.
- **Lost phone**: ten recovery codes, shown once at set-up, each sign in once. `/admin/two-factor` moves to a new phone. An owner can
  reset another admin's two-factor at `/admin/admins`. For the only owner without a phone or codes, run in Supabase's SQL editor:
  `delete from fans.admin_security where user_id = (select id from auth.users where email = '…');`
- Authenticator secrets are encrypted with the keys in `DataProtection__KeysPath`. If those keys are lost, codes from the
  app stop working for everyone; recovery codes and the SQL above still do.
- Invitations and resets write the bcrypt hash straight to `auth.users`, so the site needs no Supabase secret key.
- Five wrong codes lock an admin's second step for 15 minutes. A code can't be used twice.

## Moderators

A moderator is a fan account whose `fans.member.role` is `moderator`. They approve or take down comments, threads,
businesses and playlists on the site, and can't open the admin. Owners search for a fan by name or email and add or
remove moderators at `/admin/moderators`; it applies at once and is written to `fans.admin_log`.
Run `database/fans/028_admin_moderators.sql` before deploying the site version that uses it.

## Regulating fans

Admins with the Community section open `/admin/fans`: every fan with their posts, warnings and history. Each action needs a
reason, which the fan gets by email in their language, and is written to `fans.member_action` and `fans.admin_log`.

- **Warn**: nothing is blocked.
- **Pause** for 7 or 30 days: the fan can sign in, but not comment, start a thread, react or vote. It ends by itself.
- **Suspend**: the fan can't sign in, and every session ends (pages already open can last up to 15 minutes, without posting).
- **Undo** ends a pause or a suspension. Pausing or suspending can also take down everything the fan posted.
- A moderator can't be warned, paused or suspended until an owner removes them at `/admin/moderators`.

The rules for fans are at `/{lang}/community-guidelines` (labels `legal.guidelines.*`).
Run `database/fans/039_fan_moderation.sql` before deploying the site version that uses it.

## Home page hero

Up to eight slides, chosen by `HeroMix` and never empty. `fn_public_hero_list` (`database/public/009_hero_functions.sql`, run it before
deploying) returns today's events and articles in one union: those whose `hero_date` to `hero_date_end` holds today's month and day,
in any year. An empty `hero_date_end` means one day. Both are set in the admin's article and event
editors (`database/fans/034_admin_hero_end.sql`, run it before deploying). Articles and events come back every year;
a show of an earlier year then says "On this day" with its date. Without a hero date nothing shows. "Today" is Montréal's day.

- A day with many articles shows different ones every hour, from different sections and cultures. Breaking articles go first.
- An event that is on, but outside its hero dates, is left to "This week" below.
- They alternate with a coming event (30 days ahead at most), an open contest and one of the albums "now featuring", another every day.
- Days with little fill up to five slides with a second album and articles that have no hero date (`database/public/010_hero_filler.sql`,
  run it before deploying), others each day. An article dated for another day waits for its day.
- Pictures are shown whole and nothing is written on them, because event posters carry their own text. 16:9 fits best.

## Home page below the hero

Most of the page changes every day, so there is a reason to come back. Next to the hero: today's song and the question of the week.
Then five parts, each with a jump link:

- **For you:** what is new from who the fan follows (the last 30 days), or an invitation to follow or join.
- **This week:** events of the next seven days with "I'm going", or the first ones after, and anniversaries.
- **Listen:** the radio, six artists a day with a song to play, albums (those featured first) and fans' playlists.
- **Services:** the business directory, the store, the app, and adding an event, a business or a conversation.
- **Explore:** stories from `StoryMix`: one per culture in turn, others each day. A culture with a story from the last seven days goes
  first. Articles are often added dozens at a time for one culture, so "the newest" would all be about one place. The lists are
  cached for ten minutes per language (`HomeStories`), as is the song catalog.

## Alerts and the weekly email

Fans follow artists and cultures (`/{siteId}/{lang}/follow`). Their account page lists what is new from them, and they can ask
for two emails at `/{lang}/account/emails` (also offered after a follow and when joining): **alerts**, one a day at most, from
9 am their time, and a **weekly email** on Fridays (`database/fans/029_alerts.sql`).

- Both are off for every fan until they say yes. `fans.email_consent` keeps what they were shown, when and where, and every
  change of mind (Canada's anti-spam law puts the proof on the sender). Never import addresses into `fans.email_pref`.
- Nothing is asked or sent until an owner adds a mailing address and switches emails on at `/admin/emails`. That page also
  sets the daily limit (Resend's free plan stops at 100 a day, sign-in codes included) and sends the owner a sample.
- `FanEmailWorker` runs every 15 minutes, so App Service needs **Always on**. It notes when each song, article and event first
  became public (`fans.alert_item`), because drafts can wait for weeks and their own dates don't say. Nothing is announced twice.
  `FanEmails__Enabled=false` stops it; it is off in Development.
- Each email has a one-click unsubscribe link that needs no sign-in (`/{lang}/email/stop/{key}/{list}`, RFC 8058). Those links must
  keep working for at least 60 days after an email is sent.
- Links in emails, event reminders included, open `Email__SiteUrl`; without it, the app's own Azure address. Set it to
  `https://kreyolmusic.com` once that domain shows this site, and not before: from then on the Azure address and
  `www.kreyolmusic.com` also send visitors there (`MainAddressMiddleware`).

A Development run sends real email if `Resend__ApiKey` is set: unset it to have emails written to the log.
Run 029 before deploying the site version that uses it.

## A member's account

`/{lang}/account` shows what is new from who the member follows, their artists, cultures, events and playlists, and an open contest.
Empty parts offer something to start with: artists and cultures to follow in one press, coming events, and what is new on the
site. The menu beside it, on every account page, is the list in `AccountMenu`: add an entry there for a new page.

## Fans with each other

Notifications, fan pages, following, blocking, reports, and replies that go live at once (`Core/Social/FanConnections.cs`,
`Pages/Fans`). Run `database/fans/041_fan_connections.sql` before deploying the site version that uses it.

- **Bell.** Database triggers write a notification when a reply goes live, someone reacts, a fan is followed, or a followed fan
  starts a thread. Reactions to one post share one line. Notifications are kept 90 days. Without JavaScript, and on phones, the bell
  is a link to the page.
- **Email about replies** (`replies` in `fans.email_pref`, off until the fan says yes): once a day at most, between 9 am and 9 pm
  where the fan lives, only for replies still unread after 10 minutes. It counts towards the daily cap on `/admin/emails`.
- **Fan page.** Open by default with the name, photo and live posts. Culture, favourite music, artists and playlists show only when the
  fan ticks them. Email, city and events never show. The pages are `noindex`.
- **Trusted fans.** After 3 approved posts, with nothing refused and no warning in 90 days, replies appear right away. New threads,
  polls, and replies with a link, phone number or email address still wait. A refused or taken-down post or a warning takes trust away.
  Admins can decide otherwise on the fan's page in `/admin/fans`.
- **To check.** Live replies nobody has read yet and everything fans reported, on `/admin/community?status=check`, in To do, and on
  `/{lang}/moderation?status=check`. Reported ones come first.

## Community topics

Each community thread has one topic. The list, with its names in every language, is in `fans.topic`
(`database/fans/022_thread_topics.sql`), so another app can read the same one through `fans.fn_public_social_topic_list()`.
Admins with the community section add, rename, order and hide topics on `/admin/community/topics`.
Run 022 before deploying the site version that uses it.

## Community polls

A thread can carry a poll: its title is the question, with 2 to 6 answers (`database/fans/025_polls.sql`). Fans add one
while writing a thread, or later on the thread's page while nobody has voted. Votes count at once and can be changed;
only totals are ever shown. The answers are public text, so they are approved with the thread, and an author who adds a
poll to an approved thread sends it back for review. Run 025 before deploying the site version that uses it.

Visitors can comment or vote before signing in: what they wrote waits in an encrypted cookie (`PendingPosts`, one hour)
and is posted when they are back. Shared threads get a picture with the question (`ThreadPicture`, SkiaSharp). Their share
links and `og:url` use the address the visitor is on, so they work before kreyolmusic.com moves to this site.

## Question of the week and what to read next

An admin with the community section pins one live thread on `/admin/community` (Live tab) as the question of the week.
It stands at the top of the Community page until another one is pinned or it is unpinned; taking the thread down hides
it too. `fans.weekly_question` keeps every past one (`database/fans/026_related_question.sql`).

Under each live thread: three more threads (same topic first), a song and an article. The song is by an artist the
thread names, else from its culture. The article is about that artist, else it fits the topic
(`fans.topic.news_subcategories`; empty means any article) and shares words with the title. The song and article are
kept for 10 minutes. Run 026 before deploying the site version that uses it.

## Recipes and "More like this"

An article with a heading "Ingredients" over a list and a heading "Preparation" over a numbered list, in any of the seven
languages, gets the `Recipe` JSON-LD instead of `NewsArticle` (`RecipeReader`). Servings and times are read from the line
that starts with "Servings", "Yield" or "Yield and time", and left out when they aren't there or aren't clear.

Under each article (`MoreLikeThis`): articles on the same subject from the same culture, one from its Music & Dance articles
and a song. Under each event: the next events, articles from its culture and the radio. The articles are the ones that follow
in the list, going round at the end, so older ones are linked too. The lists are kept for 10 minutes.

## Automatic translation

`TranslationWorker` runs every 2 minutes and translates up to 15 texts that have no translation yet: published articles,
events and artist biographies (saved in their `public.*_localized` tables, so the old site shows them too), contributor
bios and live community threads with their poll answers (kept in `fans.translation`). It never changes a translation that exists. Text goes to
DeepSeek without its author's name, account or email. Pages show "Translated automatically" until someone edits the text.

An owner switches it on, picks what to translate and sets the monthly limit in US dollars at `/admin/translations`; it
starts switched off. Before each request the most it can cost is set aside in `fans.translation_spend`, and the request is
not sent if that could pass the limit. Costs are counted at DeepSeek's peak rate (`Ai:DeepSeek:InputPrice` and the
others): update those when the model or the prices change. On Azure, turn on "Always On" so the timer keeps running.
Run `database/fans/027_translation.sql` before deploying the site version that uses it, then `036_quiz.sql` and
`042_poll_translation.sql` (poll answers). Run 042 again if 027 or 036 is ever rerun.

## Daily culture quiz

One question a day with four answers, the same for everyone, at `/{lang}/quiz` and in "Today" on the home page. The day changes
at midnight in Montréal. Anyone can answer once: a member's answer is kept in `fans.quiz_answer` and counts for their score and
days in a row; a visitor's stays in the `km_quiz` cookie for two days and becomes theirs if they sign in the same day.

`QuizDrafter` runs with `TranslationWorker` and asks DeepSeek for questions, each from one published article, historical event or
artist biography. The draft must quote the sentence that proves its answer, and is refused if that sentence isn't in the source.
It keeps up to 10 drafts waiting, until 30 days are filled, tries at most 40 texts a day, and never uses a text twice. It shares
the switch and the monthly limit at `/admin/translations`.

Nothing shows until an admin with the community section approves it at `/admin/quiz`, for a chosen day or the first free one.
Approved questions are then translated before anything else (kind `quiz`); each translation can be corrected on the question's page.
Run `database/fans/036_quiz.sql` before deploying the site version that uses it, and again if `027_translation.sql` is ever rerun.

## Fan playlists

A signed-in fan picks catalog songs that have a YouTube link, names the list and shares its page
(`database/fans/023_playlists.sql`). Anyone with the link can open and play it at once, unless the fan chose
"Only me". Until a moderator approves it on `/{lang}/moderation/playlists` it stays off the public Playlists page and
out of search engines; a moderator can also take it down. Changing the name or description of an approved list sends
it back for review. Limits: 100 songs per list, 50 lists per fan. Run 023 before deploying the site version that uses
it: the Music page reads it.

The newest approved lists show on the home page, which invites fans to make one while there are none. The menu links to
the full list under Music.

The edit page helps fans who don't know the catalog: it offers a mix of songs that changes daily, the artists with their
photos, a preview of each song, and a search that forgives spelling (`SongCatalog`, `SongSearch`). All of it comes from the
songs and artists cached for ten minutes, so a new song takes that long to show there. Songs have no genre or culture in the
catalog, so there is no way to browse by those.

A playlist invites its visitors to make their own: `/{lang}/playlists/copy?from={id}` starts one from its songs, and asks
them to sign in only to save (`database/fans/032_playlist_copy.sql`, run it before deploying).

`playlist-player.js` plays the songs in order with YouTube's IFrame API: YouTube's own `playlist` setting could skip the first
song. That page alone allows scripts from www.youtube.com, and only while a song is open.

Share links and `og:url` on playlists, artists and events use the address the visitor is on, like shared threads.

## Contests

Owners create contests at `/admin/contests`; fans enter for free at `/{lang}/contests`, once per account
(`database/fans/033_contests.sql`, then `040_contest_extra_rules.sql`: run them before deploying).

- **Rules** are written from the form, in English and French, and kept as they were when the contest was published. Have a
  lawyer read them before the first contest. Only Canada and the United States can be chosen (`ContestForm.AllowedCountries`).
  The owner can add **extra rules** of their own, in both languages; the site shows them but doesn't check them.
- **Prizes** can come from a business partner, with its name, logo and link. When the partner ships the prize, the rules and the
  winner's page say that it gets the winner's address.
- **Draw**: at most 10 minutes after the closing (Montréal time) the site draws the winners at random, once, and notes it in the
  activity log. Moderators, admins and suspended accounts can't win. `Contests__DrawEnabled=false` stops the worker; it is off
  in Development, where opening the closed contest in the admin draws it.
- **Winners**: an owner checks them, then sends the emails. A winner has 10 days and one try at a math question; otherwise the
  owner draws someone else. The address is deleted when the prize is marked as sent.
- **Social media**: the contest's admin page makes the pictures (`/contests/{id}/{en|fr}-{square|wide}.png`) and the texts to post.

## QR codes

Owners make QR codes to print at `/admin/qr-codes`, for an event, a contest, a playlist, a business, the radio app or any public page
of the site (`database/fans/035_short_links.sql`, run it before deploying).

- A code holds a short link, `/go/{code}`, which counts the scan and redirects to the page in the visitor's language. An owner can
  change where it leads without printing again. If the event or playlist is gone, it opens the page that lists them.
- It only ever leads to this site; the radio app goes through `/app`, which picks the store for each phone.
- Scans are totals per day (`fans.short_link_day`), with nothing about who scanned.
- The address in the codes is `Email__SiteUrl`, or the Azure address without it. The admin says not to print until that setting is
  `https://kreyolmusic.com`. Codes made before keep working while the app still answers on its Azure address (`AllowedHosts`).

## Business directory (/{lang}/marketplace)

A business picks one or more ways to buy (`fans.store.ways`: in person, online shop, mobile app, booking, chat,
delivery, video call, quote) and one of them for its main button, so an app or an online shop needs no address.
`?way=` filters the directory. A country also finds the online shops, apps and video-call services that serve it.
An approved business stays listed. The older free period and monthly price are still stored but not used or shown.
Until credits are switched on, everything in a listing is free.

### Badge, reviews and reports

- **Badge.** An owner asks for it for free. An admin with the Business section calls the phone number, confirms the place and
  sees the business papers (`/admin/business/badges`); all three are needed. It lasts 12 months. A new name, phone, WhatsApp
  number or address hides it until an admin checks the change. Owners are promised an answer within 5 working days
  (`VerifyModel.AnswerDays`).
- **Reviews.** A signed-in member gives 1 to 5 stars and a note, once per business. An admin reads each one before it appears
  (`/admin/business/reviews`) and refuses it only when it breaks a rule. The average shows from 3 reviews. Owners reply, and can
  ask once for a review to be checked.
- **Reports.** Only the team sees them (`/admin/business/reports`). An admin asks the owner, puts an orange notice on the
  listing, suspends it, or closes the reports. A business under a notice is not promoted on other pages.
- Documents and receipts are kept in the database (`fans.store_private_file`), open only to admins with the Business section,
  and are deleted once the team decides.

Run `database/fans/038_business_trust.sql` before deploying the site version that uses it, and again if
`010_member_profile.sql` is ever rerun (both define the member's data download).

## Credits (/{lang}/account/credits, /admin/credits)

Fans use credits to add more to a listing or to promote a business or an event. Prices, packs (US dollars) and the
welcome credits are stored in the database and changed at `/admin/credits`, owners only.

- **Off by default.** Run `database/fans/030_credits.sql` before deploying; nothing changes for anyone until an owner
  switches credits on. Switching on gives businesses already listed 30 free days and every active fan the welcome credits.
- One way to buy is free. Extra ways, photos and video are paid by the month, up to the price of a full listing, and
  only once the business is approved. Without enough credits, a listing stays online with its main way to buy; nothing
  is deleted, and the rest comes back when there are credits again.
- Promotions (first in category, top of the events page, weekly email, homepage) have a limited number of places. The
  weekly email mention is offered only while that email is switched on at `/admin/emails`.
- Every movement is a row in `fans.credit_entry`. A background job renews listings every 15 minutes and emails a
  reminder a week before credits run short. `Credits__Enabled=false` stops the job; it is off in Development.
- Packs are paid on Stripe Checkout, so no card number reaches this site. Set `Stripe__SecretKey` and
  `Stripe__WebhookSecret`; without them packs are not offered. In Stripe, send `checkout.session.completed` and
  `checkout.session.async_payment_succeeded` to `/api/stripe/webhook`. A pack is credited once, however often Stripe calls.
- A refund made in Stripe does not take the credits back: do that by hand at `/admin/credits`.

## Fan sign-in, how it works

No Supabase Auth is used. Everything lives in the `fans` schema (`database/fans/001_fans_schema.sql`).

1. The fan enters an email. A random 6-digit code is emailed through Resend. Only an HMAC of the code
   is stored. A code lasts 10 minutes, allows 5 tries, and asking for a new one cancels the old one.
   Limits: 3 codes per email and 20 per IP address per 15 minutes.
2. A correct code signs the fan in. New fans pick a display name, language and home culture on `/join`.
3. The session is two HttpOnly cookies: a 15-minute signed access token (`km_at`, JWT HS256) and a
   30-day refresh token (`km_rt`, stored only as a SHA-256 hash). Refresh tokens rotate on every use;
   replaying an old one revokes that whole session family (theft detection).
4. "Sign out everywhere" revokes every refresh token of the fan.

`database/fans/maintenance.sql` schedules a daily job in the database (pg_cron, 07:10 UTC) that deletes sign-in codes after 7 days,
expired sessions after 7 days, signed-out ones after 30 days and security log entries after 12 months and notifications after 90 days. Run it once, as the database owner.

## Events

Read from `tevent` / `tevent_localized`. An event is public when `review_status = 'published'` and
`event_status` is `ac` or `published` (any case). The events page shows four groups:

1. **Upcoming and happening now**: shows and events whose last day is today or later.
2. **Coming up in history**: `historical` events whose anniversary falls in the next 60 days.
3. **Recent events**: the last 20 past shows and events.
4. **More from history**: the other historical events, by next anniversary.

Event links (`event_action_url`, social URLs) are shown only if they are http(s).

**Place, "I'm going" and reminders** (`database/fans/024_event_place_going.sql`; run it before deploying the site version that uses it):

- A fan's event needs a country and a city, or "online"; the venue and street address are optional. Admins can add a
  place to any event. It is kept in `fans.event_place`, not in the shared `tevent` table. Only events with a place get
  the `Event` JSON-LD, because Google requires a location.
- Signed-in fans say "I'm going" on upcoming events (`fans.event_going`). The page shows how many are going, never who.
- Fans who tick the box get one email the day before, between 9 am and 9 pm in their profile's time zone (Eastern time
  without one). `EventReminderWorker` looks for due reminders every 15 minutes, so App Service needs **Always on**.
  Set `Reminders__Enabled=false` to turn it off; it is off in Development.

## Comments, reactions and the community page

Tables: `fans.comment`, `fans.reaction`, `fans.thread` (`database/fans/002_social.sql`).

- Signed-in fans can comment on articles, events and shared playlists (`031_playlist_comments.sql`, run it before deploying) and react with 👍 ❤️ 🔥 👏 😂.
- **Every comment, thread and reply is stored as `inactive`**, except plain replies of trusted fans (see Fans with each other). The public sees only `active` ones.
  The author sees their own inactive posts, marked "waiting for approval".
- Admins and moderators open `/{lang}/moderation`, which lists waiting, active and refused items with
  Activate, Refuse and Deactivate buttons. A refused post stays `inactive` with `refused_at` set: it leaves the waiting
  list, and its author reads "Not approved". They can switch an item either way at any time. Each change is logged
  in `fans.audit_log`.
- Reactions have no text, so they count immediately and need no approval.
- Comments are plain text (no HTML). A fan can post 10 comments or threads per 10 minutes.
- Times are written in UTC; `social.js` shows them in the visitor's own time zone (`<time data-local>`).
- Live updates: `wwwroot/js/social.js` polls `/api/social/{type}/{id}` every 20 seconds while the
  tab is visible, adds newly approved comments, removes deactivated ones and refreshes reaction counts.
  Everything also works without JavaScript.

To make someone a moderator, an owner uses `/admin/moderators` (see Moderators above).

## Tests

```bash
dotnet test                       # unit tests only; integration tests are skipped
KREYOL_TEST_DB="Host=localhost;Username=kreyol_test;Password=test;Database=kreyol_test" dotnet test
```

`KREYOL_TEST_DB` must point to a **throwaway** database: the integration tests drop and recreate
stub tables and the `fans` schema in it. Never point it at production.

## Deploying on Azure App Service

The site runs on **Azure App Service for Linux** (.NET 10). GitHub Actions runs the tests on every pull
request, and every push to `main` is tested, published and deployed. Supabase is in `us-east-1`, so put the
app in **East US** to keep database calls short.

One-time setup:

1. Create a **Web App**: publish *Code*, runtime stack *.NET 10*, OS *Linux*, region *East US*, plan B1 or larger.
   In *Configuration*: **HTTPS only** on, **Always on** on, minimum TLS 1.2, FTP off.
2. Under *Monitoring > Health check*, set the path to `/health`.
3. Under *Settings > Environment variables*, add the settings listed in `deploy/azure-app-settings.example.txt`.
   Secrets live only there (or in Key Vault references), never in the repository.
   - Use Supabase's **Session pooler** connection string. The direct `db.<ref>.supabase.co` address is
     IPv6-only and App Service can't reach it. The user name is `kreyol_web.<project-ref>`.
     The pooler accepts 15 connections by default (*Database > Settings > Connection pooling* in Supabase). The site uses
     at most 7 (`DatabasePool`), so that the old and the new version both fit during a deploy. After raising the pooler's limit,
     add `Maximum Pool Size=<a little under half of it>` to the connection string.
4. Link GitHub: in the Web App, *Deployment Center* > Source **GitHub** > `sinfoca` / `public.kreyolmusic` /
   `main`, authentication **User-assigned identity**, Save. Azure creates an identity trusted for this
   repository's `main` branch and stores its IDs as `AZUREAPPSERVICE_*` secrets in GitHub (no password).
   Azure also commits its own workflow file; delete it, because `.github/workflows/ci-deploy.yml` uses
   the same secrets and also runs the tests first. (Done for the `kreyolmusic` app.)
5. Push to `main` (or run the workflow by hand) and check `/health` on the app's default domain (shown on its *Overview* page).
6. Add `kreyolmusic.com` and `www.kreyolmusic.com` under *Custom domains* with a free managed
   certificate, then point DNS at the app.

The site runs straight from the deployed zip file (`WEBSITE_RUN_FROM_PACKAGE=1`, which the workflow sets), so its own
folder is read-only: the app may write only under `/home/data`. The old version keeps its files until Azure restarts
the site on the new ones. `/version` shows the commit that is running; the workflow waits for the new one to answer.
To go back to copied files, delete the setting in Azure and the workflow step that sets it, then deploy again.

What the app does differently on App Service (it detects `WEBSITE_SITE_NAME`):

- It trusts App Service's front end for the visitor's IP address (used by the rate limits) and for HTTPS.
  Only the last `X-Forwarded-For` entry, the one App Service adds, is read.
- Antiforgery and sign-in protection keys are stored in `/home/data/keys`, which every instance shares and
  which survives restarts, so scaling out or redeploying does not break forms.

### Database setup (one time, needs the owner's approval)

The app contains **no inline SQL**. Every read and write is a call to a database function whose name
starts with `fn_public_` (`DbFunction.Call` in `src/KreyolMusic.Core/Data` refuses any other name, and a
test fails the build if SQL text appears anywhere else in `src`). The functions are `security definer`
with an empty `search_path`, so the web role needs no rights on the tables themselves.

1. Apply `database/fans/001_fans_schema.sql`, then `database/fans/002_social.sql` (additive: they only
   create the `fans` schema and its tables; each is safe to run twice).
2. Create the web role:
   ```sql
   create role kreyol_web login password '<long random password>';
   grant usage on schema public, fans to kreyol_web;
   ```
3. Apply `database/public/001_public_functions.sql`, `database/public/002_search_functions.sql`,
   `database/public/003_radio_functions.sql`, `database/public/004_about_functions.sql`,
   `database/public/005_show_functions.sql`, `database/public/006_contributor_functions.sql`, `database/public/007_culture_functions.sql`,
   `database/public/008_music_search_functions.sql`, `database/public/009_hero_functions.sql`, `database/public/010_hero_filler.sql` and
   `database/fans/003_functions.sql`. Each ends by
   revoking the functions from `public`, `anon` and `authenticated` (so they are not reachable through
   the Supabase REST API) and granting `execute` to `kreyol_web`. Safe to run again after any change.
4. Use `kreyol_web` in `ConnectionStrings__Kreyol`.

The `.down.sql` files next to each function file drop those functions only.
`database/fans/001_fans_schema.down.sql` removes the fan schema and **all fan accounts**.
