// Asks Google to fill each ad on the page. When Google's script never comes (an ad blocker, a network problem),
// the empty boxes go away. Boxes Google leaves unfilled are hidden in site.css.
(() => {
  const boxes = document.querySelectorAll(".ad");
  boxes.forEach(() => {
    try { (window.adsbygoogle = window.adsbygoogle || []).push({}); } catch { /* the box stays empty */ }
  });
  addEventListener("load", () => {
    if (!window.adsbygoogle?.loaded) boxes.forEach(box => { box.hidden = true; });
  });
})();
