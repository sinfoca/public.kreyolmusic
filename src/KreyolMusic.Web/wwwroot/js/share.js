// "Copy link" on share bars: shown only when the clipboard is available.
(function () {
  if (!navigator.clipboard) return;
  document.querySelectorAll(".share-copy").forEach(function (b) {
    b.hidden = false;
    var label = b.textContent;
    b.addEventListener("click", function () {
      navigator.clipboard.writeText(b.dataset.url).then(function () {
        b.textContent = b.dataset.copied;
        setTimeout(function () { b.textContent = label; }, 2000);
      });
    });
  });
})();
