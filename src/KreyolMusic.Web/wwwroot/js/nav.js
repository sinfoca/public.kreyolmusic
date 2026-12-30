// Phone menu. Loaded in <head> without defer so the "js" class is set before the page paints:
// without JavaScript the menu stays open (the CSS only hides it under .js).
(function () {
  document.documentElement.classList.add("js");
  document.addEventListener("DOMContentLoaded", function () {
    // On phones the account menu is a row that scrolls sideways: show the page it is on.
    var here = document.querySelector(".account-nav [aria-current]");
    if (here) { var row = here.closest("ul"); row.scrollLeft = here.offsetLeft - row.offsetLeft - 48; }
    var header = document.querySelector(".site-header");
    var button = header && header.querySelector(".nav-toggle");
    if (!button) return;
    // A click elsewhere, or Escape, closes an open dropdown.
    function openMenu() { return header.querySelector("details.menu[open]"); }
    document.addEventListener("click", function (e) {
      header.querySelectorAll("details.menu[open]").forEach(function (m) { if (!m.contains(e.target)) m.open = false; });
    });
    function set(open) {
      header.classList.toggle("nav-open", open);
      button.setAttribute("aria-expanded", open ? "true" : "false");
    }
    button.addEventListener("click", function () { set(!header.classList.contains("nav-open")); });
    document.addEventListener("keydown", function (e) {
      if (e.key !== "Escape") return;
      var menu = openMenu();
      if (menu) { menu.open = false; menu.querySelector("summary").focus(); return; }
      if (header.classList.contains("nav-open")) { set(false); button.focus(); }
    });
  });
})();
