// Event editor: show the "Show" picker only for the Podcast / show category.
(function () {
  var kind = document.getElementById('event-kind');
  var show = document.getElementById('event-show');
  var hint = document.getElementById('historical-hint');
  if (!kind || !show) return;
  function sync() {
    show.hidden = kind.value !== 'show';
    if (hint) hint.hidden = kind.value !== 'historical';
  }
  kind.addEventListener('change', sync);
  sync();
})();
