// A song's cover plays it right there, one at a time; pressing it again stops it. Without this script the cover opens
// the song's album and plays it there.
document.addEventListener("click", function (e) {
  if (e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;
  var listen = e.target.closest(".song-picks a.listen[data-video]");
  if (!listen) return;
  e.preventDefault();
  var open = document.querySelector(".song-picks .preview");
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
