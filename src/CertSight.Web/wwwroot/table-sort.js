(function () {
    const collator = new Intl.Collator('fr', { numeric: true, sensitivity: 'base' });
    const numberPattern = /^-?\d+(?:[.,]\d+)?$/;

    function initialize() {
        for (const table of document.querySelectorAll('table:not([data-server-sort])')) {
            if (!table.tHead || table.tHead.rows.length !== 1 || table.tBodies.length !== 1) {
                continue;
            }

            for (const [index, header] of Array.from(table.tHead.rows[0].cells).entries()) {
                if (header.querySelector('.table-sort-button, .visually-hidden') || !header.textContent.trim()) {
                    continue;
                }

                const button = document.createElement('button');
                button.type = 'button';
                button.className = 'table-sort-button';
                button.setAttribute('aria-label', 'Trier par ' + header.textContent.trim());
                while (header.firstChild) {
                    button.appendChild(header.firstChild);
                }
                header.appendChild(button);
                button.addEventListener('click', () => sort(table, header, index));
            }
        }
    }

    function sort(table, header, index) {
        const ascending = header.getAttribute('aria-sort') !== 'ascending';
        for (const other of table.tHead.rows[0].cells) {
            other.removeAttribute('aria-sort');
        }
        header.setAttribute('aria-sort', ascending ? 'ascending' : 'descending');

        const body = table.tBodies[0];
        const rows = Array.from(body.rows, (row, position) => {
            const cell = row.cells[index];
            const value = (cell?.dataset.sortValue ?? cell?.textContent ?? '').trim().replace(/\s+/g, ' ');
            return { row, position, value: value === '—' ? '' : value };
        });
        rows.sort((a, b) => {
            if (!a.value || !b.value) {
                return Number(!a.value) - Number(!b.value) || a.position - b.position;
            }
            const comparison = numberPattern.test(a.value) && numberPattern.test(b.value)
                ? Number(a.value.replace(',', '.')) - Number(b.value.replace(',', '.'))
                : collator.compare(a.value, b.value);
            return comparison * (ascending ? 1 : -1) || a.position - b.position;
        });
        for (const { row } of rows) {
            body.appendChild(row);
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initialize);
    } else {
        initialize();
    }
    Blazor.addEventListener('enhancedload', initialize);
})();
