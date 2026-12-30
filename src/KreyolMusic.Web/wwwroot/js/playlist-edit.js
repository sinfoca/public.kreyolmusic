// The playlist edit page without reloads: songs are found while the fan types, adding or moving one keeps the page where
// it is, and a song's cover plays it right there. Without this script every link and form on the page still works.
(function () {
  var form = document.getElementById("song-search");
  var picker = document.getElementById("song-picker");
  if (!form || !picker || !window.fetch) return;
  var input = form.querySelector("input");
  var timer = 0, request = 0;

  function show(query) {
    var mine = ++request;
    clearTimeout(timer);
    return fetch(form.dataset.songs + query, { credentials: "same-origin" }).then(function (r) {
      if (!r.ok || r.redirected) throw new Error(r.status);
      return r.text();
    }).then(function (html) {
      if (mine !== request) return; // a newer search is on its way
      picker.innerHTML = html;
      history.replaceState(null, "", location.pathname + query);
    });
  }

  function search() {
    var q = input.value.trim();
    return show(q.length > 1 ? "?q=" + encodeURIComponent(q) : "");
  }

  input.addEventListener("input", function () {
    clearTimeout(timer);
    timer = setTimeout(function () { search().catch(function () { /* the Search button still works */ }); }, 250);
  });
  form.addEventListener("submit", function (e) {
    e.preventDefault();
    search().catch(function () { form.submit(); });
  });

  picker.addEventListener("click", function (e) {
    if (e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;
    var link = e.target.closest("a[data-pick]");
    if (link) {
      e.preventDefault();
      input.value = "";
      show(link.search).then(function () {
        if (!link.matches(".pick-head a")) document.getElementById("add").scrollIntoView();
        var first = picker.querySelector("a, button");
        if (first) first.focus({ preventScroll: true });
      }).catch(function () { location.href = link.href; });
      return;
    }
    var listen = e.target.closest("a.listen[data-video]");
    if (!listen) return;
    e.preventDefault();
    var open = picker.querySelector(".preview");
    var row = listen.closest("li");
    var same = open && open.parentNode === row;
    if (open) { open.parentNode.classList.remove("playing"); open.remove(); }
    if (same) return;
    var box = document.createElement("div");
    box.className = "preview video";
    var frame = document.createElement("iframe");
    frame.src = "https://www.youtube-nocookie.com/embed/" + encodeURIComponent(listen.dataset.video) + "?autoplay=1&rel=0";
    frame.title = row.querySelector("strong").textContent;
    frame.allow = "autoplay; encrypted-media; picture-in-picture";
    frame.referrerPolicy = "strict-origin-when-cross-origin";
    frame.allowFullscreen = true;
    box.appendChild(frame);
    row.appendChild(box);
    row.classList.add("playing");
  });

  // Add, remove and move: send the form, then put the new songs in place from the page that comes back.
  document.addEventListener("submit", function (e) {
    var f = e.target, button = e.submitter;
    if (!button || button.name !== "action" || !f.closest("#playlist-songs, #song-picker")) return;
    e.preventDefault();
    var body = new URLSearchParams(new FormData(f));
    body.set("action", button.value);
    button.disabled = true;
    // Not f.action: the buttons are named "action" and hide it.
    fetch(f.getAttribute("action"), { method: "POST", body: body, credentials: "same-origin" }).then(function (r) {
      if (!r.ok) throw new Error(r.status);
      return r.text();
    }).then(function (html) {
      var next = new DOMParser().parseFromString(html, "text/html");
      var songs = next.getElementById("playlist-songs");
      if (!songs) { location.reload(); return; } // signed out meanwhile
      document.getElementById("playlist-songs").innerHTML = songs.innerHTML;
      var note = next.querySelector("#main > .wrap > p.notice"); // such as "the playlist is full"
      if (note) { f.replaceWith(note); return; }
      if (button.value === "add") {
        var done = next.querySelector('#song-picker .d');
        var mark = document.createElement("span");
        mark.className = "d";
        mark.tabIndex = -1;
        mark.setAttribute("role", "status");
        mark.textContent = done ? done.textContent : "✓";
        f.replaceWith(mark);
        mark.focus({ preventScroll: true });
      } else {
        show(location.search).catch(function () { });
        var track = f.elements.track.value;
        var again = document.querySelector('#playlist-songs input[name="track"][value="' + track + '"]');
        var same = again && again.form.querySelector('button[value="' + button.value + '"]:not(:disabled)');
        if (same) same.focus();
      }
    }).catch(function () { location.reload(); });
  });
})();
