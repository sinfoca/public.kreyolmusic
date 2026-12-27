// Live comments and reactions. The page works without this script; it only adds:
//  - reactions that toggle without reloading the page
//  - newly approved comments and fresh reaction counts every 20 seconds while the tab is visible
(() => {
  "use strict";
  const POLL_MS = 20000;

  function updateCounts(section, counts, mine) {
    section.querySelectorAll(".count[data-emoji]").forEach((el) => {
      const key = el.dataset.emoji;
      el.textContent = String(counts[key] || 0);
      const button = el.closest("button");
      if (button && Array.isArray(mine)) button.setAttribute("aria-pressed", mine.includes(key) ? "true" : "false");
    });
  }

  function formatDate(iso, lang) {
    try {
      return new Intl.DateTimeFormat(lang, { dateStyle: "medium", timeStyle: "short" }).format(new Date(iso));
    } catch {
      return iso;
    }
  }

  function buildComment(c, lang) {
    const li = document.createElement("li");
    li.className = "comment new";
    li.id = "comment-" + c.id;
    li.dataset.id = String(c.id);
    const who = document.createElement("p");
    who.className = "who";
    const name = document.createElement("strong");
    name.textContent = c.author;
    const time = document.createElement("time");
    time.dateTime = c.createdAt;
    time.textContent = formatDate(c.createdAt, lang);
    if (c.avatar && c.avatar.indexOf("/fans/avatar/") === 0) {
      const img = document.createElement("img");
      img.className = "avatar"; img.src = c.avatar; img.alt = ""; img.width = 32; img.height = 32;
      who.append(img, " ");
    }
    who.append(name, " ", time);
    const text = document.createElement("p");
    text.className = "text";
    text.textContent = c.body; // plain text only, never HTML
    li.append(who, text);
    return li;
  }

  function applyComments(section, comments) {
    const list = section.querySelector("ol.comments");
    if (!list) return;
    const lang = section.dataset.lang || document.documentElement.lang;
    const activeIds = new Set(comments.map((c) => String(c.id)));

    // Remove comments a moderator has deactivated (the fan's own pending ones stay).
    list.querySelectorAll("li.comment:not(.pending)").forEach((li) => {
      if (!activeIds.has(li.dataset.id)) li.remove();
    });

    for (const c of comments) {
      const existing = list.querySelector('li[data-id="' + c.id + '"]');
      if (existing) {
        if (existing.classList.contains("pending")) {
          existing.classList.remove("pending"); // just approved
          existing.querySelector(".pending-note")?.remove();
        }
        continue;
      }
      const li = buildComment(c, lang);
      const next = [...list.children].find((x) => Number(x.dataset.id) > c.id);
      list.insertBefore(li, next || null);
    }

    const count = section.querySelector(".comment-count");
    if (count) count.textContent = "(" + comments.length + ")";
    const empty = section.querySelector("p.empty");
    if (empty) empty.hidden = list.children.length > 0;
  }

  async function poll(section) {
    if (document.hidden) return;
    try {
      const res = await fetch(section.dataset.feed, { headers: { Accept: "application/json" }, credentials: "same-origin" });
      if (!res.ok) return;
      const data = await res.json();
      applyComments(section, data.comments || []);
      updateCounts(section, data.counts || {}, data.mine);
    } catch {
      /* offline: try again next time */
    }
  }

  function wireReactions(section) {
    section.querySelectorAll("form.react-form").forEach((form) => {
      form.addEventListener("submit", async (e) => {
        e.preventDefault();
        const button = form.querySelector("button");
        if (button) button.disabled = true; // only while this request runs
        try {
          const res = await fetch(form.action, {
            method: "POST",
            body: new FormData(form),
            headers: { Accept: "application/json" },
            credentials: "same-origin",
          });
          if (res.ok) {
            const data = await res.json();
            updateCounts(section, data.counts || {}, data.mine);
          } else if (res.status === 401 || res.redirected) {
            form.submit();
          }
        } catch {
          form.submit();
        } finally {
          if (button) button.disabled = false;
        }
      });
    });
  }

  function start() {
    document.querySelectorAll("section.social[data-feed]").forEach((section) => {
      // Show every comment time in the reader's own time zone, the same way as live ones.
      const lang = section.dataset.lang || document.documentElement.lang;
      section.querySelectorAll(".comment time[datetime]").forEach((t) => (t.textContent = formatDate(t.dateTime, lang)));
      wireReactions(section);
      setInterval(() => poll(section), POLL_MS);
      document.addEventListener("visibilitychange", () => {
        if (!document.hidden) poll(section);
      });
    });
  }

  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start);
  else start();
})();
