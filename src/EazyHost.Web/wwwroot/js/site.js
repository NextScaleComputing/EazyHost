window.eazyCopy = async function (text, btn) {
    if (!text) return;
    try {
        await navigator.clipboard.writeText(text);
    } catch {
        const ta = document.createElement('textarea');
        ta.value = text;
        ta.style.position = 'fixed';
        ta.style.opacity = '0';
        document.body.appendChild(ta);
        ta.select();
        document.execCommand('copy');
        document.body.removeChild(ta);
    }

    if (btn) {
        const origHtml = btn.dataset.origHtml || btn.innerHTML;
        btn.dataset.origHtml = origHtml;
        btn.innerHTML = '<svg class="w-4 h-4 text-emerald-600" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polyline points="20 6 9 17 4 12" /></svg>';
        btn.title = 'Copied!';
        clearTimeout(btn._copyTimer);
        btn._copyTimer = setTimeout(() => {
            btn.innerHTML = origHtml;
            btn.title = 'Copy to clipboard';
        }, 1600);
    }

    showCopyToast(`Copied ${text}`);
};

function showCopyToast(message) {
    let toast = document.getElementById('eazy-copy-toast');
    if (!toast) {
        toast = document.createElement('div');
        toast.id = 'eazy-copy-toast';
        toast.className = 'fixed bottom-5 right-5 z-50 flex items-center gap-2 rounded-lg bg-slate-900 text-white px-4 py-2.5 text-sm font-medium shadow-lg transition-opacity duration-200 pointer-events-none opacity-0';
        document.body.appendChild(toast);
    }
    toast.innerHTML = '<svg class="w-4 h-4 text-emerald-400 shrink-0" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polyline points="20 6 9 17 4 12" /></svg><span></span>';
    toast.querySelector('span').textContent = message;
    toast.classList.remove('opacity-0');
    toast.classList.add('opacity-100');
    clearTimeout(toast._hideTimer);
    toast._hideTimer = setTimeout(() => {
        toast.classList.remove('opacity-100');
        toast.classList.add('opacity-0');
    }, 1800);
}

window.eazyFilterTable = function (inputId, rowSelector, emptyId) {
    const input = document.getElementById(inputId);
    if (!input) return;
    const emptyEl = emptyId ? document.getElementById(emptyId) : null;
    input.addEventListener('input', () => {
        const q = input.value.trim().toLowerCase();
        let shown = 0;
        document.querySelectorAll(rowSelector).forEach(row => {
            const match = !q || (row.dataset.search || '').includes(q);
            row.style.display = match ? '' : 'none';
            if (match) shown++;
        });
        if (emptyEl) emptyEl.classList.toggle('hidden', shown > 0);
    });
};
