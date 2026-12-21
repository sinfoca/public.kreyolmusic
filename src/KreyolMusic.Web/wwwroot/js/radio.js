// Kreyol Music Radio player. Without this script the page still has a working <audio> element.
// With it: one big play/pause button, "now playing" refreshed every 20 seconds while the page is
// visible, and a pop-out window that keeps playing while the visitor browses.
(() => {
  "use strict";
  const POLL_MS = 20000;

  function setup(root) {
    const audio = root.querySelector("audio");
    const button = root.querySelector(".radio-toggle");
    const label = button.querySelector(".label");
    const state = root.querySelector(".radio-state");
    const song = root.querySelector(".radio-song");
    const stream = audio.getAttribute("src");
    let timer = 0;

    // A live stream must not resume from an old buffer: drop the source on pause, set it again on play.
    audio.removeAttribute("src");
    audio.removeAttribute("controls");
    audio.load();
    button.hidden = false;
    const popout = root.querySelector(".radio-popout");
    if (popout) popout.hidden = false;

    function show(playing) {
      button.setAttribute("aria-pressed", playing ? "true" : "false");
      root.classList.toggle("playing", playing);
      label.textContent = playing ? root.dataset.labelPause : root.dataset.labelPlay;
    }

    function play() {
      audio.src = stream + (stream.includes("?") ? "&" : "?") + "t=" + Date.now();
      audio.play().then(() => show(true)).catch((e) => {
        show(false);
        audio.removeAttribute("src");
        // The browser may refuse to start sound in a new window until it is clicked: just wait for the click.
        if (!e || e.name !== "NotAllowedError") state.textContent = root.dataset.labelError;
      });
    }

    function stop() {
      audio.pause();
      audio.removeAttribute("src");
      audio.load();
      show(false);
    }

    button.addEventListener("click", () => (audio.paused ? play() : stop()));
    audio.addEventListener("error", () => {
      if (!audio.getAttribute("src")) return;
      show(false);
      state.textContent = root.dataset.labelError;
    });

    async function refresh() {
      try {
        const r = await fetch(root.dataset.statusUrl, { headers: { Accept: "application/json" } });
        if (!r.ok) return;
        const s = await r.json();
        if (s.onAir === false && s.listeners !== null) {
          state.textContent = root.dataset.labelOffAir;
          song.textContent = "";
          return;
        }
        state.textContent = root.dataset.labelOnAir;
        song.textContent = s.nowPlaying || "";
      } catch {
        // Keep the last known title.
      }
    }

    function schedule() {
      clearInterval(timer);
      if (document.visibilityState === "visible") {
        refresh();
        timer = setInterval(refresh, POLL_MS);
      }
    }
    document.addEventListener("visibilitychange", schedule);
    schedule();

    const link = root.querySelector("[data-popout]");
    if (link) {
      link.addEventListener("click", (e) => {
        const w = window.open(link.href, "kreyolradio", "popup,width=420,height=560");
        if (!w) return; // blocked: let the link open normally
        e.preventDefault();
        stop();
      });
    }

    // The pop-out window tries to start at once: the visitor just clicked to open it.
    if (document.body.classList.contains("radio-popup")) play();
  }

  document.querySelectorAll("[data-radio]").forEach(setup);
})();
