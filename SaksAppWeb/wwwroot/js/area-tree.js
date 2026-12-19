// Område pickers: ticking a folder means "everything in it", so its descendants are shown as implicitly ticked
// (checked, greyed out, not submitted); a folder with ticked descendants but not ticked itself shows the
// indeterminate dash. Markup: a container with data-area-tree whose children each carry data-depth and one checkbox.
(function () {
    function init(container) {
        var rows = Array.prototype.slice.call(container.querySelectorAll('[data-depth]')).map(function (el) {
            var box = el.querySelector('input[type=checkbox]');
            return { el: el, box: box, depth: parseInt(el.dataset.depth, 10), explicit: box.checked, name: (el.textContent || '').trim() };
        });

        function render() {
            var cover = [];   // stack of {depth, name} of explicitly ticked ancestors
            rows.forEach(function (r, i) {
                while (cover.length && cover[cover.length - 1].depth >= r.depth) cover.pop();
                var covered = cover.length > 0;
                r.box.disabled = covered;
                r.box.checked = covered || r.explicit;
                r.el.classList.toggle('text-muted', covered);
                r.el.title = covered ? 'Med fordi «' + cover[0].name + '» er valgt' : '';
                if (!covered && r.explicit) cover.push(r);

                var anyBelow = false;
                for (var j = i + 1; j < rows.length && rows[j].depth > r.depth; j++) {
                    if (rows[j].explicit) { anyBelow = true; break; }
                }
                r.box.indeterminate = !r.box.checked && anyBelow;
            });
        }

        rows.forEach(function (r) {
            r.box.addEventListener('change', function () { r.explicit = r.box.checked; render(); });
        });
        render();
    }
    document.querySelectorAll('[data-area-tree]').forEach(init);
})();
