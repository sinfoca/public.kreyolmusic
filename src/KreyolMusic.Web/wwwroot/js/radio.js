// Kreyol Music Radio player. Without this script the page still has a working <audio> element.
// With it: one big play/pause button, "now playing" refreshed every 20 seconds while the page is
// visible, and a pop-out window that keeps playing while the visitor browses.
// The stream takes a moment to start: the button says "Connecting…" meanwhile and ignores further presses,
// because pressing again would cancel the start. A start that fails or hangs is tried once more.
(() => {
  "use strict";
  const POLL_MS = 20000;
  const ATTEMPTS = 2;
  const RETRY_MS = 1000;
  const START_TIMEOUT_MS = 15000;

  function setup(root) {
    const audio = root.querySelector("audio");
    const button = root.querySelector(".radio-toggle");
    const label = button.querySelector(".label");
    const state = root.querySelector(".radio-state");
    const song = root.querySelector(".radio-song");
    const stream = audio.getAttribute("src");
    let timer = 0;
    let mode = "idle"; // idle, connecting, playing or failed
    let start = 0;     // the latest start; an older one that ends later must not touch the player

    // A live stream must not resume from an old buffer: drop the source on pause, set it again on play.
    audio.removeAttribute("src");
    audio.removeAttribute("controls");
    audio.load();
    button.hidden = false;
    const popout = root.querySelector(".radio-popout");
    if (popout) popout.hidden = false;

    function show(next) {
      mode = next;
      const playing = mode === "playing";
      const connecting = mode === "connecting";
      button.setAttribute("aria-pressed", playing ? "true" : "false");
      root.classList.toggle("playing", playing);
      root.classList.toggle("connecting", connecting);
      label.textContent = connecting ? root.dataset.labelConnecting : playing ? root.dataset.labelPause : root.dataset.labelPlay;
      state.textContent = mode === "failed" ? root.dataset.labelError : root.dataset.labelOnAir;
    }

    function unload() {
      audio.pause();
      audio.removeAttribute("src");
      audio.load();
    }

    function tryStream() {
      audio.src = stream + (stream.includes("?") ? "&" : "?") + "t=" + Date.now();
      let timeout = 0;
      const late = new Promise((_, reject) => {
        timeout = setTimeout(() => reject(new Error("The stream took too long to start")), START_TIMEOUT_MS);
      });
      return Promise.race([audio.play(), late]).finally(() => clearTimeout(timeout));
    }

    async function play() {
      const mine = ++start;
      show("connecting");
      for (let attempt = 1; ; attempt++) {
        try {
          await tryStream();
          if (mine === start) show("playing");
          return;
        } catch (e) {
          if (mine !== start) return; // stopped meanwhile: not a failure
          unload();
          // The browser may refuse to start sound in a new window until it is clicked: just wait for the click.
          if (attempt === 1 && e && e.name === "NotAllowedError") return show("idle");
          if (attempt === ATTEMPTS) return show("failed");
        }
        await new Promise((done) => setTimeout(done, RETRY_MS));
        if (mine !== start) return;
      }
    }

    function stop() {
      start++;
      unload();
      show("idle");
    }

    button.addEventListener("click", () => {
      if (mode === "connecting") return;
      if (audio.paused) play();
      else stop();
    });
    // The stream broke off while playing. A failed start is handled in play().
    audio.addEventListener("error", () => {
      if (mode !== "playing") return;
      unload();
      show("failed");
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
        if (mode !== "failed") state.textContent = root.dataset.labelOnAir;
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
