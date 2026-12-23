// Home hero slider. The slides are a horizontal scroll-snap row, so without JavaScript they can
// still be swiped or scrolled; this adds the arrows, the "02 / 04" counter and a gentle autoplay.
(function () {
  var root = document.querySelector(".hero-slider");
  var track = root && root.querySelector(".slides");
  if (!track) return;
  var slides = track.querySelectorAll(".slide");
  var current = root.querySelector(".slider-current");
  var prev = root.querySelector(".slider-prev");
  var next = root.querySelector(".slider-next");
  if (slides.length < 2) return;
  root.classList.add("slider-ready");

  function index() { return Math.round(track.scrollLeft / track.clientWidth); }
  function go(i) {
    var n = (i + slides.length) % slides.length;
    track.scrollTo({ left: n * track.clientWidth, behavior: reduced ? "auto" : "smooth" });
  }
  function show() {
    var i = index();
    if (current) current.textContent = String(i + 1).padStart(2, "0");
  }
  var reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  var timer = null, stopped = false;
  function stop() { clearInterval(timer); timer = null; }
  function start() { if (!reduced && !stopped && !timer) timer = setInterval(function () { go(index() + 1); }, 7000); }

  var ticking = false;
  track.addEventListener("scroll", function () {
    if (ticking) return;
    ticking = true;
    requestAnimationFrame(function () { ticking = false; show(); });
  }, { passive: true });
  prev && prev.addEventListener("click", function () { stopped = true; stop(); go(index() - 1); });
  next && next.addEventListener("click", function () { stopped = true; stop(); go(index() + 1); });
  root.addEventListener("mouseenter", stop);
  root.addEventListener("mouseleave", start);
  root.addEventListener("focusin", stop);
  root.addEventListener("touchstart", function () { stopped = true; stop(); }, { passive: true });
  document.addEventListener("visibilitychange", function () { document.hidden ? stop() : start(); });
  root.addEventListener("keydown", function (e) {
    if (e.key === "ArrowLeft") { stopped = true; stop(); go(index() - 1); }
    if (e.key === "ArrowRight") { stopped = true; stop(); go(index() + 1); }
  });
  show();
  start();
})();
