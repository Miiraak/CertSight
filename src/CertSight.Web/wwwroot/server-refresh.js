(function () {
    let timer;

    function scheduleRefresh() {
        clearTimeout(timer);
        if (!document.querySelector('[data-server-auto-refresh]')) {
            return;
        }

        const page = window.location.href;
        timer = setTimeout(() => {
            if (window.location.href === page && document.querySelector('[data-server-auto-refresh]')) {
                window.location.reload();
            }
        }, 30000);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', scheduleRefresh);
    } else {
        scheduleRefresh();
    }
    Blazor.addEventListener('enhancedload', scheduleRefresh);
})();
