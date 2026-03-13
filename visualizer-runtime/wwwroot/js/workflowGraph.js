export function saveWindowScrollPosition(storageKey) {
    if (!storageKey) {
        return;
    }

    sessionStorage.setItem(storageKey, String(window.scrollY || 0));
}

export function restoreWindowScrollPosition(storageKey) {
    if (!storageKey) {
        return;
    }

    const storedValue = sessionStorage.getItem(storageKey);
    if (storedValue === null) {
        return;
    }

    const scrollY = Number.parseFloat(storedValue);
    if (Number.isNaN(scrollY)) {
        sessionStorage.removeItem(storageKey);
        return;
    }

    requestAnimationFrame(() => window.scrollTo({ top: scrollY, behavior: "auto" }));
    sessionStorage.removeItem(storageKey);
}
