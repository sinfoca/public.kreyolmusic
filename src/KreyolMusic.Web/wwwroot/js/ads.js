// Loads Google's ads and asks it to fill each box on the page. Boxes Google leaves unfilled are hidden in site.css.
(() => {
  const { client, personalized } = document.currentScript.dataset;
  const boxes = document.querySelectorAll(".ad");
  const hide = () => boxes.forEach(box => { box.hidden = true; });

  // Quebec's privacy law may require a yes before ad cookies, and Google's consent message only covers Europe. So there are
  // no ads, and no request to Google, where the computer's own settings look like Quebec: its time zone (shared with Ontario,
  // and with the Maritimes for the Magdalen Islands) or Canadian French. Nothing is looked up or sent to find out.
  // It misses a visitor in Quebec whose computer is set up as American.
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  const zones = ["America/Toronto", "America/Montreal", "America/Blanc-Sablon", "America/Halifax", "America/Iqaluit", "America/Nipigon", "Canada/Eastern", "Canada/Atlantic"];
  if (zones.includes(zone) || navigator.languages.some(l => l.toLowerCase() === "fr-ca")) return hide();

  const queue = window.adsbygoogle = window.adsbygoogle || [];
  queue.requestNonPersonalizedAds = personalized === "1" ? 0 : 1; // before the first request
  boxes.forEach(() => queue.push({}));
  const google = document.createElement("script");
  google.async = true;
  google.crossOrigin = "anonymous";
  google.src = "https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js?client=" + client;
  google.onerror = hide; // an ad blocker or a network problem: no empty boxes
  document.head.append(google);
})();
