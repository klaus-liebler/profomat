// Finanzen: Text in die Zwischenablage kopieren (Prompt für den KI-Chat). Kein Inline-Skript (CSP).
export async function kopieren(text) {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    } catch {
        return false;
    }
}

// Ablagefläche für PDFs (Beschlussliste per Claude-API): beim Ziehen hervorheben. Das Ablegen selbst übernimmt das darüberliegende InputFile.
export function ablage(element) {
    if (!element) {
        return;
    }
    let tiefe = 0;
    const an = () => element.classList.add('pm-ablage-aktiv');
    const aus = () => { tiefe = 0; element.classList.remove('pm-ablage-aktiv'); };
    element.addEventListener('dragenter', () => { tiefe++; an(); });
    element.addEventListener('dragleave', () => { if (--tiefe <= 0) { aus(); } });
    element.addEventListener('drop', aus);
}
