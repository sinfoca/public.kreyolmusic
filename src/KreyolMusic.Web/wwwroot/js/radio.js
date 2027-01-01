// Kreyol Music Radio player. Without this script the page still has a working <audio> element.
// With it: one big play/pause button, "now playing" refreshed every 20 seconds while the page is
// visible, and a pop-out window that keeps playing while the visitor browses.
// The stream takes a moment to start: the button says "Connecting…" meanwhile and ignores further presses,
// because pressing again would cancel the start.
// Some browsers (Edge 159 on Windows) receive the live MP3 but never start playing it. When the browser's own
// player fails or hangs, the script fetches the stream and feeds it to the player piece by piece instead, and
// remembers that for the next press.
(() => {
  "use strict";
  const POLL_MS = 20000;
  const RETRY_MS = 1000;
  const START_TIMEOUT_MS = 15000;
  const SWITCH_MS = 5000; // how long the browser's own player gets when feeding is possible
  const KEEP_S = 30;      // seconds of played sound kept in memory while feeding
  const MP3 = "audio/mpeg";
  const FEED_KEY = "radio-feed";
  const canFeed = "MediaSource" in window && MediaSource.isTypeSupported(MP3);

  function feedFirst() {
    try { return canFeed && localStorage.getItem(FEED_KEY) === "1"; } catch { return false; }
  }

  function rememberFeed(on) {
    try {
      if (on) localStorage.setItem(FEED_KEY, "1");
      else localStorage.removeItem(FEED_KEY);
    } catch {
      // Storage is off: the next press finds out again.
    }
  }

  function setup(root) {
    const audio = root.querySelector("audio");
    const button = root.querySelector(".radio-toggle");
    const label = button.querySelector(".label");
    const state = root.querySelector(".radio-state");
    const song = root.querySelector(".radio-song");
    const stream = audio.getAttribute("src");
    let timer = 0;
    let mode = "idle"; // idle, connecting, playing or failed
    let feeding = null; // stops the fetch while the script feeds the player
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
      if (feeding) feeding.abort();
      feeding = null;
      audio.pause();
      audio.removeAttribute("src");
      audio.load();
    }

    function streamUrl() {
      return stream + (stream.includes("?") ? "&" : "?") + "t=" + Date.now();
    }

    function playDirect() {
      audio.src = streamUrl();
      return audio.play();
    }

    function playFed() {
      const control = feeding = new AbortController();
      const media = new MediaSource();
      const url = URL.createObjectURL(media);
      audio.src = url;
      const broken = pump(media, url, control).catch((e) => {
        if (control.signal.aborted) return new Promise(() => {}); // stopped on purpose
        if (mode === "playing") broke();
        throw e;
      });
      return Promise.race([audio.play(), broken]);
    }

    async function pump(media, url, control) {
      await new Promise((open) => media.addEventListener("sourceopen", open, { once: true }));
      URL.revokeObjectURL(url);
      const buffer = media.addSourceBuffer(MP3);
      const settled = () => new Promise((done) => buffer.addEventListener("updateend", done, { once: true }));
      const response = await fetch(streamUrl(), { signal: control.signal, cache: "no-store", credentials: "omit" });
      if (!response.ok || !response.body) throw new Error("The stream answered " + response.status);
      const reader = response.body.getReader();
      for (;;) {
        const { done, value } = await reader.read();
        if (done) throw new Error("The stream ended");
        if (control.signal.aborted) return;
        buffer.appendBuffer(value);
        await settled();
        if (control.signal.aborted) return;
        // Paused by the keyboard or the system: let go, and join the live stream again on the next press.
        if (mode === "playing" && audio.paused) return stop();
        if (audio.currentTime > KEEP_S * 2) {
          buffer.remove(0, audio.currentTime - KEEP_S);
          await settled();
        }
      }
    }

    function within(ms, playing) {
      let timeout = 0;
      const late = new Promise((_, reject) => {
        timeout = setTimeout(() => reject(new Error("The stream took too long to start")), ms);
      });
      return Promise.race([playing, late]).finally(() => clearTimeout(timeout));
    }

    async function play() {
      const mine = ++start;
      show("connecting");
      const ways = !canFeed ? [playDirect, playDirect] : feedFirst() ? [playFed, playDirect] : [playDirect, playFed];
      for (let i = 0; i < ways.length; i++) {
        const way = ways[i];
        try {
          await within(canFeed && way === playDirect && i === 0 ? SWITCH_MS : START_TIMEOUT_MS, way());
          if (mine !== start) return;
          if (i > 0 && canFeed) rememberFeed(way === playFed);
          show("playing");
          return;
        } catch (e) {
          if (mine !== start) return; // stopped meanwhile: not a failure
          unload();
          // The browser may refuse to start sound in a new window until it is clicked: just wait for the click.
          if (i === 0 && e && e.name === "NotAllowedError") return show("idle");
          if (i === ways.length - 1) return show("failed");
        }
        if (!canFeed) await new Promise((done) => setTimeout(done, RETRY_MS));
        if (mine !== start) return;
      }
    }

    function broke() {
      unload();
      show("failed");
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
      if (mode === "playing") broke();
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
