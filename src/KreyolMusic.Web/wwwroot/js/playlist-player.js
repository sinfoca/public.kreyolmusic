// Plays a fan's playlist in the page's own order: when a song ends the next one starts, and pressing ▶ on a song plays it
// in the open player. YouTube's own "playlist" setting is not used: it could start with the second song. Uses YouTube's
// IFrame API. Without it (or without JavaScript) the chosen song still plays, and ▶ opens the page on another one.
(function () {
  var frame = document.getElementById("playlist-player");
  if (!frame) return;
  var rows = Array.prototype.slice.call(document.querySelectorAll(".track-list li[data-video]"));
  var title = document.querySelector("#player .now-title");
  var problem = document.querySelector("#player .problem");
  var watch = problem.querySelector("a");
  var current = rows.findIndex(function (r) { return r.getAttribute("aria-current") === "true"; });
  var picked = true; // the visitor chose this song; false when it follows another
  var player = null;

  function show(index) {
    current = index;
    rows.forEach(function (r, i) {
      if (i === index) r.setAttribute("aria-current", "true"); else r.removeAttribute("aria-current");
    });
    var row = rows[index];
    title.textContent = row.dataset.number + ". " + row.dataset.title;
    history.replaceState(null, "", row.querySelector("a.play:not(.add)").href);
  }

  function play(index, byVisitor) {
    if (!rows[index]) return;
    picked = byVisitor;
    problem.hidden = true;
    show(index);
    player.loadVideoById(rows[index].dataset.video);
  }

  function onState(e) {
    if (e.data === 1) problem.hidden = true;
    if (e.data === 0) play(current + 1, false);
  }

  // The song was removed from YouTube, or its owner doesn't allow it on other sites. Say so, and go on by itself only
  // when the visitor didn't ask for this very song.
  function onError() {
    var failed = current;
    watch.href = "https://www.youtube.com/watch?v=" + rows[failed].dataset.video;
    problem.hidden = false;
    if (!picked) setTimeout(function () { if (current === failed && !problem.hidden) play(failed + 1, false); }, 4000);
  }

  function ready() {
    player = new YT.Player(frame, {
      host: "https://www.youtube-nocookie.com",
      events: {
        onReady: function () {
          rows.forEach(function (row, i) {
            row.querySelector("a.play:not(.add)").addEventListener("click", function (e) {
              if (e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;
              e.preventDefault();
              play(i, true);
              document.getElementById("player").scrollIntoView({ block: "center" });
            });
          });
        },
        onStateChange: onState,
        onError: onError
      }
    });
  }

  window.onYouTubeIframeAPIReady = ready;
  var s = document.createElement("script");
  s.src = "https://www.youtube.com/iframe_api";
  document.head.appendChild(s);
})();
