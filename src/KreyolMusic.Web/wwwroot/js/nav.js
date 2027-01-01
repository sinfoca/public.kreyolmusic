// Phone menu. Loaded in <head> without defer so the "js" class is set before the page paints:
// without JavaScript the menu stays open (the CSS only hides it under .js).
(function () {
  document.documentElement.classList.add("js");
  document.addEventListener("DOMContentLoaded", function () {
    // On phones the account menu is a row that scrolls sideways: show the page it is on.
    var here = document.querySelector(".account-nav [aria-current]");
    if (here) { var row = here.closest("ul"); row.scrollLeft = here.offsetLeft - row.offsetLeft - 48; }
    // A menu beside what a fan wrote closes with a click elsewhere or Escape.
    document.addEventListener("click", function (e) {
      document.querySelectorAll("details.fan-menu[open]").forEach(function (m) { if (!m.contains(e.target)) m.open = false; });
    });
    document.addEventListener("keydown", function (e) {
      var menu = e.key === "Escape" && document.querySelector("details.fan-menu[open]");
      if (menu) { menu.open = false; menu.querySelector("summary").focus(); }
    });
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
    bellPanel(header);
  });

  // On wide screens the bell opens the latest notifications under it. Anywhere else, or if they can't be loaded, it is a link
  // to their page.
  function bellPanel(header) {
    var bell = header.querySelector(".bell-wide");
    if (!bell || !window.fetch) return;
    var panel = null, asked = 0;
    bell.setAttribute("aria-expanded", "false");
    function close(focus) {
      asked++;
      if (!panel) return;
      panel.remove(); panel = null;
      bell.setAttribute("aria-expanded", "false");
      if (focus) bell.focus();
    }
    bell.addEventListener("click", function (e) {
      if (e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;
      e.preventDefault();
      if (panel) { close(); return; }
      var mine = ++asked;
      fetch(bell.dataset.panel, { credentials: "same-origin" }).then(function (r) {
        if (!r.ok || r.redirected) throw new Error("no panel");
        return r.text();
      }).then(function (html) {
        if (mine !== asked) return;
        panel = document.createElement("section");
        panel.className = "bell-panel";
        panel.tabIndex = -1;
        panel.setAttribute("aria-label", bell.dataset.title);
        panel.innerHTML = html; // our own page
        bell.after(panel);
        bell.setAttribute("aria-expanded", "true");
        panel.focus();
      }).catch(function () { location.href = bell.href; });
    });
    document.addEventListener("click", function (e) {
      if (panel && !panel.contains(e.target) && !bell.contains(e.target)) close();
    });
    document.addEventListener("keydown", function (e) { if (e.key === "Escape" && panel) close(true); });
  }
})();
