# Translations

The site supports seven languages in the URL: `en`, `ht` (Kreyòl), `fr`, `es`, `pt`, `zh`, `ja`.

## Interface text

Button labels, headings and messages live in `src/KreyolMusic.Web/Infrastructure/UiText.cs`.
English and French are filled in. Every other language falls back to English, key by key.

Kreyòl is intentionally left to the team: machine translation of Haitian Creole is often wrong,
and the audience will notice. To add a language, copy the `fr` block, translate each value,
and open a pull request.

## Sign-in email

The login-code email text is in `src/KreyolMusic.Core/Fans/LoginCodeEmail.cs` (English and French today).
Other languages get the English email until a reviewed translation is added there.

## Article content

Articles come from `tnews_localized`. When an article has no row for the requested language,
the page shows the original text with a notice, and its canonical URL points to the original
language, so search engines do not index duplicates. `zh` and `ja` URLs use the English slug.
