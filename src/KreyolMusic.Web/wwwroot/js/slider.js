// Home hero slider. The slides are a horizontal scroll-snap row, so without JavaScript they can still be swiped, or
// opened from the titles below them; this adds the arrows, the current title, a gentle autoplay and its pause button.
(function () {
  var root = document.querySelector(".hero-slider");
  var track = root && root.querySelector(".slides");
  if (!track) return;
  var slides = track.querySelectorAll(".slide");
  if (slides.length < 2) return;
  var rail = root.querySelector(".hero-rail");
  var links = root.querySelectorAll(".hero-rail a");
  var current = root.querySelector(".slider-current");
  var pause = root.querySelector(".slider-pause");
  var reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  var timer = null, stopped = reduced;
  root.classList.add("slider-ready");

  function index() { return Math.round(track.scrollLeft / track.clientWidth); }
  function go(i) {
    var n = (i + slides.length) % slides.length;
    track.scrollTo({ left: n * track.clientWidth, behavior: reduced ? "auto" : "smooth" });
  }
  // Brings the current title into view, without moving the page.
  function follow(i) {
    var item = links[i] && links[i].parentNode;
    if (!item || rail.scrollWidth <= rail.clientWidth) return;
    var left = item.getBoundingClientRect().left - rail.getBoundingClientRect().left + rail.scrollLeft;
    rail.scrollTo({ left: left - (rail.clientWidth - item.offsetWidth) / 2, behavior: reduced ? "auto" : "smooth" });
  }
  var shown = -1;
  function show() {
    var i = index();
    if (i !== shown) { shown = i; follow(i); }
    if (current) current.textContent = String(i + 1);
    links.forEach(function (a, n) { n === i ? a.setAttribute("aria-current", "true") : a.removeAttribute("aria-current"); });
    // Slides out of view keep out of the Tab order.
    slides.forEach(function (s, n) { s.inert = n !== i; });
  }
  function hold() { clearInterval(timer); timer = null; }
  function start() { if (!stopped && !timer) timer = setInterval(function () { go(index() + 1); }, 7000); }
  function setStopped(value) {
    stopped = value;
    stopped ? hold() : start();
    pause.textContent = stopped ? "\u25B6" : "\u275A\u275A";
    pause.setAttribute("aria-label", pause.getAttribute(stopped ? "data-play" : "data-pause"));
  }
  function pick(i) { setStopped(true); go(i); }

  var ticking = false;
  track.addEventListener("scroll", function () {
    if (ticking) return;
    ticking = true;
    requestAnimationFrame(function () { ticking = false; show(); });
  }, { passive: true });
  links.forEach(function (a, n) { a.addEventListener("click", function (e) { e.preventDefault(); pick(n); }); });
  root.querySelector(".slider-prev").addEventListener("click", function () { pick(index() - 1); });
  root.querySelector(".slider-next").addEventListener("click", function () { pick(index() + 1); });
  pause.hidden = false;
  pause.addEventListener("click", function () { setStopped(!stopped); });
  root.addEventListener("mouseenter", hold);
  root.addEventListener("mouseleave", start);
  root.addEventListener("focusin", hold);
  root.addEventListener("focusout", function (e) { if (!root.contains(e.relatedTarget)) start(); });
  track.addEventListener("touchstart", function () { setStopped(true); }, { passive: true });
  document.addEventListener("visibilitychange", function () { document.hidden ? hold() : start(); });
  root.addEventListener("keydown", function (e) {
    if (e.key === "ArrowLeft") pick(index() - 1);
    if (e.key === "ArrowRight") pick(index() + 1);
  });
  show();
  setStopped(stopped);
})();
