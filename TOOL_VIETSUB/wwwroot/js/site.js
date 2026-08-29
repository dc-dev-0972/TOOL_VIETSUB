(() => {
    "use strict";

    const initializeShowcase = (root) => {
        const tabs = Array.from(root.querySelectorAll("[data-showcase-tab]"));
        const panels = Array.from(root.querySelectorAll("[data-showcase-panel]"));
        const captions = Array.from(root.querySelectorAll("[data-showcase-caption]"));

        const select = (code, moveFocus = false) => {
            tabs.forEach((tab) => {
                const active = tab.dataset.showcaseTab === code;
                tab.classList.toggle("is-active", active);
                tab.setAttribute("aria-selected", active ? "true" : "false");
                tab.tabIndex = active ? 0 : -1;
                if (active && moveFocus) tab.focus();
            });

            panels.forEach((panel) => {
                const active = panel.dataset.showcasePanel === code;
                panel.classList.toggle("is-active", active);
                panel.hidden = !active;
                if (!active) panel.querySelector("video")?.pause();
            });

            captions.forEach((caption) => {
                const active = caption.dataset.showcaseCaption === code;
                caption.classList.toggle("is-active", active);
                caption.hidden = !active;
            });
        };

        tabs.forEach((tab, index) => {
            tab.addEventListener("click", () => select(tab.dataset.showcaseTab));
            tab.addEventListener("keydown", (event) => {
                let targetIndex = index;
                if (["ArrowRight", "ArrowDown"].includes(event.key)) targetIndex = (index + 1) % tabs.length;
                else if (["ArrowLeft", "ArrowUp"].includes(event.key)) targetIndex = (index - 1 + tabs.length) % tabs.length;
                else if (event.key === "Home") targetIndex = 0;
                else if (event.key === "End") targetIndex = tabs.length - 1;
                else return;

                event.preventDefault();
                select(tabs[targetIndex].dataset.showcaseTab, true);
            });
        });

        panels.forEach((panel) => {
            const video = panel.querySelector("video");
            const error = panel.querySelector(".showcase-media-error");
            if (!video || !error) return;
            video.addEventListener("error", () => {
                video.hidden = true;
                error.hidden = false;
            });
        });
    };

    document.querySelectorAll("[data-showcase]").forEach(initializeShowcase);

    const categorySelect = document.querySelector("[data-showcase-category-select]");
    if (categorySelect) {
        const title = document.querySelector("[data-showcase-upload-title]");
        const description = document.querySelector("[data-showcase-upload-description]");
        const sort = document.querySelector("[data-showcase-upload-sort]");
        categorySelect.addEventListener("change", () => {
            const option = categorySelect.selectedOptions[0];
            if (!option) return;
            if (title) title.value = option.dataset.title ?? "";
            if (description) description.value = option.dataset.description ?? "";
            if (sort) sort.value = option.dataset.sort ?? "";
        });
    }
})();
