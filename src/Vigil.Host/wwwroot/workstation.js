window.vigil = {
    ready() { document.body.dataset.vigilReady = "true"; },
    async post(path, data) {
        try {
            const token = await fetch('/api/session/token', { cache: 'no-store' });
            if (!token.ok) return { status: token.status, data: null };
            const { token: value } = await token.json();
            const response = await fetch(path, {
                method: 'POST', cache: 'no-store',
                headers: { 'X-Vigil-CSRF': value, ...(data ? { 'Content-Type': 'application/json' } : {}) },
                body: data ? JSON.stringify(data) : undefined
            });
            const body = response.headers.get('Content-Type')?.includes('json') ? await response.json() : null;
            return { status: response.status, data: body };
        } catch {
            return { status: 0, data: null };
        }
    },
    async download(path, filename) {
        try {
            const response = await fetch(path, { cache: 'no-store' });
            if (!response.ok || response.redirected) return false;
            const url = URL.createObjectURL(await response.blob());
            const link = document.createElement('a');
            link.href = url;
            link.download = filename;
            link.click();
            setTimeout(() => URL.revokeObjectURL(url), 5000);
            return true;
        } catch {
            return false;
        }
    },
    saveCsv(base64, filename) {
        const bytes = Uint8Array.from(atob(base64), character => character.charCodeAt(0));
        const url = URL.createObjectURL(new Blob([bytes], {type:'text/csv;charset=utf-8'}));
        const link = document.createElement('a');
        link.href = url;
        link.download = filename;
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 5000);
    },
    closeDialog(element) { if (element.open) element.close(); },
    showDialog(element) { if (!element.open) element.showModal(); }
};
