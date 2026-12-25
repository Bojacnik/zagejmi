// Helpers for Components/Layout/MainLayout.razor.
//
// The page itself never scrolls; only the <main> content area does. Browsers reset or restore the window's scroll
// position on navigation but not an inner scroller's, so the layout calls these.

const positions = new Map();

export function rememberScroll(element) {
    element?.addEventListener("scroll", () => positions.set(location.pathname, element.scrollTop), { passive: true });
}

export function scrollToTop(element) {
    element?.scrollTo({ top: 0, left: 0, behavior: "instant" });
}

export function scrollBack(element) {
    element?.scrollTo({ top: positions.get(location.pathname) ?? 0, left: 0, behavior: "instant" });
}
