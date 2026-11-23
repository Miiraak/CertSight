// Keeps the Worker banner in sync with the real state of the Worker, so that it disappears once the problem is fixed.
(function () {
    const refresh = async () => {
        const banner = document.querySelector('[data-worker-status]');
        if (!banner || document.hidden) {
            return;
        }

        try {
            const running = banner.dataset.showRunning === 'true';
            const response = await fetch('/status/worker?running=' + running, { credentials: 'same-origin' });
            if (!response.ok) {
                return;
            }

            const template = document.createElement('template');
            template.innerHTML = (await response.text()).trim();
            const fresh = template.content.firstElementChild;
            if (fresh && fresh.innerHTML !== banner.innerHTML) {
                banner.innerHTML = fresh.innerHTML;
            }
        } catch {
            // Network hiccup: the next tick tries again.
        }
    };

    setInterval(refresh, 15000);
})();
