// Suggestions under the search boxes while someone types, ready to open. A box with data-suggest-start also offers topics,
// cultures and coming events before anything is typed. The arrow keys move through them, Enter opens one, Escape closes
// the list. Without this script the box still searches.
document.querySelectorAll("form[data-suggest]").forEach(function (form) {
  if (!window.fetch) return;
  var input = form.querySelector('input[type="search"]');
  var panel = document.createElement("div");
  panel.className = "suggest";
  panel.hidden = true;
  form.appendChild(panel);
  input.setAttribute("role", "combobox");
  input.setAttribute("aria-autocomplete", "list");
  input.setAttribute("aria-expanded", "false");
  input.setAttribute("aria-controls", "suggest-list");

  var known = {}, timer = 0, request = 0, shown = null, active = -1;
  var start = form.hasAttribute("data-suggest-start") && form.dataset.suggestStart !== "false";

  function text() { return input.value.trim(); }
  function options() { return panel.querySelectorAll('[role="option"]'); }

  function mark(i) {
    var all = options();
    if (all[active]) all[active].setAttribute("aria-selected", "false");
    active = i;
    if (!all[i]) { input.removeAttribute("aria-activedescendant"); return; }
    all[i].setAttribute("aria-selected", "true");
    all[i].scrollIntoView({ block: "nearest" });
    input.setAttribute("aria-activedescendant", all[i].id);
  }

  function toggle(open) {
    panel.hidden = !open;
    input.setAttribute("aria-expanded", String(open && options().length > 0));
    if (!open) mark(-1);
  }

  function close() { clearTimeout(timer); request++; toggle(false); }

  function show(q, html) {
    if (shown !== q) {
      panel.innerHTML = html;
      panel.scrollTop = 0;
      shown = q;
      active = -1;
      input.removeAttribute("aria-activedescendant");
      // "See all" is the search this box does anyway.
      var all = panel.querySelector("a[data-all]");
      if (all) all.href = form.getAttribute("action") + "?q=" + encodeURIComponent(q);
    }
    toggle(panel.childElementCount > 0);
  }

  function look() {
    clearTimeout(timer);
    var q = text();
    if (q.length < 2 && (q || !start)) { close(); return; }
    var mine = ++request;
    if (known[q] !== undefined) { show(q, known[q]); return; }
    timer = setTimeout(function () {
      var url = form.dataset.suggest;
      fetch(url + (url.indexOf("?") < 0 ? "?" : "&") + "q=" + encodeURIComponent(q), { credentials: "same-origin" }).then(function (r) {
        if (!r.ok) throw new Error(r.status);
        return r.text();
      }).then(function (html) {
        known[q] = html;
        if (mine === request) show(q, html); // else a newer search is on its way
      }).catch(function () { if (mine === request) toggle(false); });
    }, q ? 200 : 0);
  }

  input.addEventListener("input", look);
  function open() {
    if (!panel.hidden) return;
    if (shown && text() === shown) toggle(true);
    else if (start && !text()) look();
  }
  input.addEventListener("focus", open);
  // After Escape the box still has the focus.
  input.addEventListener("click", open);
  input.addEventListener("keydown", function (e) {
    if (e.isComposing) return;
    var count = options().length;
    if ((e.key === "ArrowDown" || e.key === "ArrowUp") && !panel.hidden && count) {
      e.preventDefault();
      // One step before the first is the box itself, so what was typed can be searched again.
      var next = active + (e.key === "ArrowDown" ? 1 : -1);
      mark(next < -1 ? count - 1 : next >= count ? -1 : next);
    } else if (e.key === "ArrowDown" && panel.hidden) { e.preventDefault(); look(); }
    else if (e.key === "Enter" && !panel.hidden && active >= 0) { e.preventDefault(); options()[active].click(); }
    else if (e.key === "Escape" && !panel.hidden) { e.preventDefault(); close(); }
  });
  // Pressing a suggestion must not take the focus from the box first, which would close the list.
  panel.addEventListener("mousedown", function (e) { e.preventDefault(); });
  // A song on the page that is open already only changes the part after #.
  panel.addEventListener("click", function (e) { if (e.target.closest("a") && !e.ctrlKey && !e.metaKey && !e.shiftKey) close(); });
  form.addEventListener("focusout", function (e) { if (!form.contains(e.relatedTarget)) close(); });
  form.addEventListener("submit", close);
});
