// Small helpers for every admin page. Everything works without them too.
(function () {
  // The Create and name menus close on a click elsewhere, or with Escape.
  document.addEventListener('click', function (ev) {
    document.querySelectorAll('details.pop[open]').forEach(function (d) { if (!d.contains(ev.target)) d.open = false; });
  });
  document.addEventListener('keydown', function (ev) {
    if (ev.key !== 'Escape') return;
    document.querySelectorAll('details.pop[open]').forEach(function (d) { d.open = false; d.querySelector('summary').focus(); });
  });
  // On a phone the tabs scroll sideways: start at the one that is open.
  document.querySelectorAll('.admin-tabs [aria-current]').forEach(function (a) {
    a.parentElement.scrollLeft = a.offsetLeft - a.parentElement.offsetLeft - 16;
  });
  // A field that must be filled in may be inside a closed card: open it, so the browser can point at it.
  document.addEventListener('invalid', function (ev) {
    for (var d = ev.target.closest('details'); d; d = d.parentElement && d.parentElement.closest('details')) d.open = true;
  }, true);
})();
