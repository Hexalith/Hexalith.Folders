// FluentLink delegates fragments to Blazor, which scrolls without moving keyboard focus.
// Keep navigation with Fluent and restore native focus for same-workspace evidence only.
function focusEvidence(event) {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey
        || (event.type === "keydown" && event.key !== "Enter")) {
        return;
    }

    const link = event.target.closest?.("fluent-link.trust-evidence");
    if (!link) {
        return;
    }

    const target = new URL(link.href, document.baseURI);
    if (target.origin === location.origin && target.pathname === location.pathname && target.hash) {
        const section = document.getElementById(target.hash.slice(1));
        if (section?.matches(".workspace-evidence > fluent-accordion-item")) {
            section.expanded = true;
            requestAnimationFrame(() => section.expandbutton?.focus());
        }
    }
}

document.addEventListener("keydown", focusEvidence, true);
document.addEventListener("click", focusEvidence, true);
