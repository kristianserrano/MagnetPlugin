(function () {
    "use strict";

    const TOKEN_STORAGE_KEY = "magnet.groupManager.token";
    const TOKEN_HEADER = "X-Magnet-Token";
    const LAUNCH_HASH_PREFIX = "#launch=";
    const API_SESSION_PATH = "/api/session";
    const API_LAYOUT_PATH = "/api/layout";
    const SVG_NS = "http://www.w3.org/2000/svg";
    const BUCKET_UNGROUPED = "__ungrouped__";
    const BUCKET_HIDDEN = "__hidden__";

    const DEFAULT_MAX_GROUP_NAME_LENGTH = 60;
    const POLL_RETRY_DELAY_MS = 2000;

    const HORIZONTAL_GRID_WIDTH = 24;
    const HORIZONTAL_GRID_HEIGHT = 12;
    const VERTICAL_GRID_WIDTH = 12;
    const VERTICAL_GRID_HEIGHT = 24;

    const SPECIAL_TYPE = {
        NEXT_DISPLAY: "nextDisplay",
        PREVIOUS_DISPLAY: "previousDisplay",
        CENTER: "center",
        RESTORE: "restore",
        STAY_ON_TOP: "stayOnTop"
    };

    const state = {
        token: null,
        version: -1,
        layout: null,
        seedLayout: null,
        commands: [],
        commandsById: new Map(),
        reservedNames: ["Hidden", "Ungrouped"],
        maxGroupNameLength: DEFAULT_MAX_GROUP_NAME_LENGTH,
        saveInFlight: false,
        saveQueued: false,
        dragState: null,
        modalAction: null,
        lastFocusedBeforeModal: null,
        pollAbort: null,
        sessionDead: false
    };

    const els = {
        syncBadge: document.getElementById("sync-badge"),
        resetBtn: document.getElementById("reset-defaults-btn"),
        errorBanner: document.getElementById("error-banner"),
        errorBannerText: document.getElementById("error-banner-text"),
        errorBannerDismiss: document.getElementById("error-banner-dismiss"),
        sessionExpired: document.getElementById("session-expired"),
        appMain: document.getElementById("app-main"),
        navCountHorizontal: document.getElementById("nav-count-horizontal"),
        navCountVertical: document.getElementById("nav-count-vertical"),
        addGroupHorizontal: document.getElementById("add-group-horizontal"),
        addGroupVertical: document.getElementById("add-group-vertical"),
        groupsHorizontal: document.getElementById("groups-horizontal"),
        groupsVertical: document.getElementById("groups-vertical"),
        traysHorizontal: document.getElementById("trays-horizontal"),
        traysVertical: document.getElementById("trays-vertical"),
        modalBackdrop: document.getElementById("modal-backdrop"),
        modalTitle: document.getElementById("modal-title"),
        modalDescription: document.getElementById("modal-description"),
        modalForm: document.getElementById("modal-form"),
        modalInputGroup: document.getElementById("modal-input-group"),
        modalNameInput: document.getElementById("modal-name-input"),
        modalError: document.getElementById("modal-error"),
        modalCancelBtn: document.getElementById("modal-cancel-btn"),
        modalSubmitBtn: document.getElementById("modal-submit-btn")
    };

    function createEl(tag, className, text) {
        const node = document.createElement(tag);
        if (className) {
            node.className = className;
        }
        if (text !== undefined && text !== null) {
            node.textContent = text;
        }
        return node;
    }

    function createSvgEl(tag, attrs) {
        const node = document.createElementNS(SVG_NS, tag);
        if (attrs) {
            for (const [k, v] of Object.entries(attrs)) {
                node.setAttribute(k, String(v));
            }
        }
        return node;
    }

    function setBadge(text, variant) {
        els.syncBadge.textContent = text;
        els.syncBadge.classList.remove("is-saved", "is-error");
        if (variant === "saved") {
            els.syncBadge.classList.add("is-saved");
        } else if (variant === "error") {
            els.syncBadge.classList.add("is-error");
        }
    }

    function showError(message) {
        els.errorBannerText.textContent = message;
        els.errorBanner.classList.remove("hidden");
        setBadge("Error", "error");
    }

    function clearError() {
        els.errorBanner.classList.add("hidden");
        els.errorBannerText.textContent = "";
    }

    function showSessionExpired() {
        state.sessionDead = true;
        if (state.pollAbort) {
            state.pollAbort.abort();
        }
        sessionStorage.removeItem(TOKEN_STORAGE_KEY);
        els.appMain.classList.add("hidden");
        els.resetBtn.disabled = true;
        els.sessionExpired.classList.remove("hidden");
        setBadge("Disconnected", "error");
    }

    async function initSession() {
        const hash = window.location.hash || "";
        if (hash.startsWith(LAUNCH_HASH_PREFIX)) {
            const code = hash.slice(LAUNCH_HASH_PREFIX.length);
            history.replaceState(null, "", window.location.pathname + window.location.search);
            const res = await fetch(API_SESSION_PATH, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ code: code })
            });
            if (!res.ok) {
                showSessionExpired();
                return false;
            }
            const payload = await res.json();
            if (!payload || !payload.token) {
                showSessionExpired();
                return false;
            }
            state.token = payload.token;
            sessionStorage.setItem(TOKEN_STORAGE_KEY, state.token);
            return true;
        }

        const stored = sessionStorage.getItem(TOKEN_STORAGE_KEY);
        if (!stored) {
            showSessionExpired();
            return false;
        }
        state.token = stored;
        return true;
    }

    async function apiFetch(path, options) {
        const opts = Object.assign({}, options);
        const headers = Object.assign({}, opts.headers || {});
        if (state.token) {
            headers[TOKEN_HEADER] = state.token;
        }
        opts.headers = headers;
        const res = await fetch(path, opts);
        if (res.status === 401) {
            showSessionExpired();
            throw new Error("Session expired");
        }
        return res;
    }

    function cloneLayout(layout) {
        return {
            version: layout.version || 1,
            horizontal: cloneAxisLayout(layout.horizontal),
            vertical: cloneAxisLayout(layout.vertical)
        };
    }

    function cloneAxisLayout(axisLayout) {
        const src = axisLayout || {};
        return {
            groups: Array.isArray(src.groups)
                ? src.groups.map(function (g) {
                    return {
                        id: g.id,
                        name: g.name,
                        commandIds: Array.isArray(g.commandIds) ? g.commandIds.slice() : []
                    };
                })
                : [],
            ungroupedOrder: Array.isArray(src.ungroupedOrder) ? src.ungroupedOrder.slice() : [],
            hidden: Array.isArray(src.hidden) ? src.hidden.slice() : []
        };
    }

    function axisLabelForKey(axisKey) {
        return axisKey === "vertical" ? "Vertical" : "Horizontal";
    }

    function normalizeLayoutForCommands(rawLayout, commands) {
        const layout = cloneLayout(rawLayout || { version: 1, horizontal: {}, vertical: {} });
        const byId = new Map();
        for (const cmd of commands) {
            byId.set(cmd.id, cmd);
        }

        normalizeAxisSection(layout.horizontal, "Horizontal", commands, byId);
        normalizeAxisSection(layout.vertical, "Vertical", commands, byId);
        return layout;
    }

    function claimValidAxisIds(ids, axisLabel, byId, claimed) {
        return ids.filter(function (id) {
            const cmd = byId.get(id);
            if (!cmd || cmd.axis !== axisLabel || claimed.has(id)) {
                return false;
            }
            claimed.add(id);
            return true;
        });
    }

    function normalizeAxisSection(section, axisLabel, allCommands, byId) {
        const claimed = new Set();

        section.hidden = claimValidAxisIds(section.hidden, axisLabel, byId, claimed);
        for (const group of section.groups) {
            group.commandIds = claimValidAxisIds(group.commandIds, axisLabel, byId, claimed);
        }
        section.ungroupedOrder = claimValidAxisIds(section.ungroupedOrder, axisLabel, byId, claimed);

        for (const cmd of allCommands) {
            if (cmd.axis === axisLabel && !claimed.has(cmd.id)) {
                claimed.add(cmd.id);
                section.ungroupedOrder.push(cmd.id);
            }
        }
    }

    function applyServerPayload(payload) {
        state.version = typeof payload.version === "number" ? payload.version : 0;
        state.commands = Array.isArray(payload.commands) ? payload.commands : [];
        state.commandsById = new Map();
        for (const cmd of state.commands) {
            state.commandsById.set(cmd.id, cmd);
        }
        if (Array.isArray(payload.reservedNames)) {
            state.reservedNames = payload.reservedNames;
        }
        if (typeof payload.maxGroupNameLength === "number") {
            state.maxGroupNameLength = payload.maxGroupNameLength;
        }
        state.seedLayout = payload.seedLayout
            ? normalizeLayoutForCommands(payload.seedLayout, state.commands)
            : null;
        state.layout = normalizeLayoutForCommands(payload.layout, state.commands);
    }

    async function loadInitialLayout() {
        const res = await apiFetch(API_LAYOUT_PATH, { method: "GET" });
        if (!res.ok) {
            const err = await safeReadError(res, "Failed to load layout.");
            showError(err);
            return false;
        }
        const payload = await res.json();
        applyServerPayload(payload);
        els.sessionExpired.classList.add("hidden");
        els.appMain.classList.remove("hidden");
        els.resetBtn.disabled = false;
        renderAll();
        setBadge("Live", "saved");
        return true;
    }

    async function safeReadError(res, fallback) {
        try {
            const data = await res.json();
            if (data && typeof data.error === "string" && data.error.length > 0) {
                return data.error;
            }
        } catch (_e) {
            // Fall back to default message.
        }
        return fallback;
    }

    async function commitLayoutChange() {
        renderAll();
        if (state.saveInFlight) {
            state.saveQueued = true;
            return;
        }

        state.saveInFlight = true;
        setBadge("Saving…", null);

        try {
            do {
                state.saveQueued = false;
                const snapshot = cloneLayout(state.layout);
                const res = await apiFetch(API_LAYOUT_PATH, {
                    method: "PUT",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(snapshot)
                });

                if (!res.ok) {
                    const msg = await safeReadError(res, "Failed to save changes.");
                    showError(msg);
                    await reloadAuthoritativeState();
                    return;
                }

                const result = await res.json();
                if (result && typeof result.version === "number") {
                    state.version = result.version;
                }
                clearError();
                setBadge("Saved", "saved");
            } while (state.saveQueued && !state.sessionDead);
        } catch (err) {
            if (!state.sessionDead) {
                showError("Could not reach the Magnet plugin web service.");
            }
        } finally {
            state.saveInFlight = false;
        }
    }

    async function reloadAuthoritativeState() {
        try {
            const res = await apiFetch(API_LAYOUT_PATH, { method: "GET" });
            if (res.ok) {
                const payload = await res.json();
                applyServerPayload(payload);
                renderAll();
            }
        } catch (_e) {
            // Session handler or banner already reflects error.
        }
    }

    async function pollForUpdates() {
        while (!state.sessionDead) {
            const controller = new AbortController();
            state.pollAbort = controller;
            try {
                const res = await apiFetch(API_LAYOUT_PATH + "?since=" + encodeURIComponent(String(state.version)), {
                    method: "GET",
                    signal: controller.signal
                });
                if (res.status === 204) {
                    continue;
                }
                if (res.ok) {
                    const payload = await res.json();
                    if (typeof payload.version === "number"
                        && payload.version > state.version
                        && !state.saveInFlight
                        && !state.saveQueued
                        && !state.dragState) {
                        applyServerPayload(payload);
                        renderAll();
                        setBadge("Synced", "saved");
                    }
                } else {
                    await delay(POLL_RETRY_DELAY_MS);
                }
            } catch (_err) {
                if (state.sessionDead) {
                    return;
                }
                await delay(POLL_RETRY_DELAY_MS);
            }
        }
    }

    function delay(ms) {
        return new Promise(function (resolve) {
            setTimeout(resolve, ms);
        });
    }

    function buildCommandGlyphSvg(cmd) {
        const isPortrait = cmd.axis === "Vertical"
            || (cmd.gridHeight || HORIZONTAL_GRID_HEIGHT) > (cmd.gridWidth || HORIZONTAL_GRID_WIDTH);
        const gw = cmd.gridWidth || (isPortrait ? VERTICAL_GRID_WIDTH : HORIZONTAL_GRID_WIDTH);
        const gh = cmd.gridHeight || (isPortrait ? VERTICAL_GRID_HEIGHT : HORIZONTAL_GRID_HEIGHT);
        const svg = createSvgEl("svg", {
            class: isPortrait ? "command-glyph is-portrait" : "command-glyph",
            viewBox: "0 0 " + gw + " " + gh,
            preserveAspectRatio: "none",
            "aria-hidden": "true"
        });

        svg.appendChild(createSvgEl("rect", {
            x: 0,
            y: 0,
            width: gw,
            height: gh,
            class: "command-glyph-bg"
        }));

        if (Array.isArray(cmd.rects) && cmd.rects.length > 0) {
            for (const r of cmd.rects) {
                if (Array.isArray(r) && r.length === 4) {
                    const isInterior = r[0] > 0.01
                        && r[1] > 0.01
                        && (r[0] + r[2]) < (gw - 0.01)
                        && (r[1] + r[3]) < (gh - 0.01);
                    svg.appendChild(createSvgEl("rect", {
                        x: r[0],
                        y: r[1],
                        width: r[2],
                        height: r[3],
                        rx: isInterior ? 1 : 0.4,
                        class: "command-glyph-active"
                    }));
                }
            }
            return svg;
        }

        // Special-command glyphs matching MagnetPillRenderer proportions.
        if (cmd.specialType === SPECIAL_TYPE.NEXT_DISPLAY || cmd.specialType === SPECIAL_TYPE.PREVIOUS_DISPLAY) {
            const pointRight = cmd.specialType === SPECIAL_TYPE.NEXT_DISPLAY;
            const tipX = pointRight ? gw * 0.78 : gw * 0.22;
            const shoulderX = pointRight ? gw * 0.46 : gw * 0.54;
            const baseEdgeX = pointRight ? 0 : gw;
            svg.appendChild(createSvgEl("polygon", {
                points: baseEdgeX + ",0 " + shoulderX + ",0 " + tipX + "," + (gh * 0.5) + " " + shoulderX + "," + gh + " " + baseEdgeX + "," + gh,
                class: "command-glyph-active"
            }));
        } else if (cmd.specialType === SPECIAL_TYPE.RESTORE) {
            svg.appendChild(createSvgEl("rect", {
                x: gw * 0.12,
                y: gh * 0.30,
                width: gw * 0.56,
                height: gh * 0.56,
                rx: 1.2,
                class: "command-glyph-active"
            }));
        } else if (cmd.specialType === SPECIAL_TYPE.STAY_ON_TOP) {
            svg.appendChild(createSvgEl("rect", {
                x: gw * 0.10,
                y: gh * 0.14,
                width: gw * 0.56,
                height: gh * 0.58,
                rx: 1.2,
                class: "command-glyph-secondary"
            }));
            svg.appendChild(createSvgEl("rect", {
                x: gw * 0.32,
                y: gh * 0.28,
                width: gw * 0.58,
                height: gh * 0.58,
                rx: 1.2,
                class: "command-glyph-active"
            }));
        } else {
            // SPECIAL_TYPE.CENTER and any unrecognized special command default to centered window.
            svg.appendChild(createSvgEl("rect", {
                x: gw * 0.22,
                y: gh * 0.20,
                width: gw * 0.56,
                height: gh * 0.60,
                rx: 1.2,
                class: "command-glyph-active"
            }));
        }

        return svg;
    }

    function renderAll() {
        if (!state.layout) {
            return;
        }
        renderAxis("horizontal", els.groupsHorizontal, els.traysHorizontal, els.navCountHorizontal);
        renderAxis("vertical", els.groupsVertical, els.traysVertical, els.navCountVertical);
    }

    function renderAxis(axisKey, groupsContainer, traysContainer, navCountEl) {
        const section = state.layout[axisKey];
        let visibleCount = section.ungroupedOrder.length;
        for (const g of section.groups) {
            visibleCount += g.commandIds.length;
        }
        navCountEl.textContent = String(visibleCount);

        const groupNodes = [];
        if (section.groups.length === 0) {
            groupNodes.push(createEl("div", "empty-drop-hint", "No custom groups yet. Click “+ New Group” to create one."));
        } else {
            section.groups.forEach(function (group, index) {
                groupNodes.push(buildGroupCard(axisKey, section, group, index));
            });
        }
        groupsContainer.replaceChildren.apply(groupsContainer, groupNodes);

        const ungroupedTray = buildTrayCard(
            axisKey,
            section,
            BUCKET_UNGROUPED,
            "Ungrouped",
            "Shown as siblings alongside groups in the picker and dynamic folder",
            section.ungroupedOrder,
            false
        );

        const hiddenTray = buildTrayCard(
            axisKey,
            section,
            BUCKET_HIDDEN,
            "Hidden",
            "Excluded from both the Actions picker and dynamic folder",
            section.hidden,
            true
        );

        traysContainer.replaceChildren(ungroupedTray, hiddenTray);
    }

    function buildGroupCard(axisKey, section, group, groupIndex) {
        const card = createEl("article", "group-card");
        card.dataset.axis = axisKey;
        card.dataset.groupId = group.id;

        const header = createEl("div", "card-header");
        const headerLeft = createEl("div", "card-header-left");

        const handle = createEl("span", "drag-handle", "⋮⋮");
        handle.title = "Drag to reorder group";
        handle.setAttribute("aria-hidden", "true");
        handle.draggable = true;
        handle.addEventListener("dragstart", function (e) {
            state.dragState = { kind: "group", axis: axisKey, groupId: group.id };
            card.classList.add("is-dragging");
            if (e.dataTransfer) {
                e.dataTransfer.effectAllowed = "move";
                e.dataTransfer.setData("text/plain", group.id);
            }
        });
        handle.addEventListener("dragend", function () {
            card.classList.remove("is-dragging");
            clearDropHighlights();
            state.dragState = null;
        });

        const titleWrap = createEl("div", "card-title-group");
        const titleRow = createEl("div", "card-title-row");
        titleRow.appendChild(createEl("h3", "card-title", group.name));
        titleRow.appendChild(createEl("span", "pill-count", String(group.commandIds.length)));
        titleWrap.appendChild(titleRow);

        headerLeft.appendChild(handle);
        headerLeft.appendChild(titleWrap);

        const actions = createEl("div", "card-actions");

        const upBtn = createEl("button", "btn btn-ghost btn-icon", "↑");
        upBtn.type = "button";
        upBtn.disabled = groupIndex === 0;
        upBtn.setAttribute("aria-label", "Move group " + group.name + " up");
        upBtn.addEventListener("click", function () {
            moveGroupByOffset(axisKey, groupIndex, -1);
        });

        const downBtn = createEl("button", "btn btn-ghost btn-icon", "↓");
        downBtn.type = "button";
        downBtn.disabled = groupIndex === section.groups.length - 1;
        downBtn.setAttribute("aria-label", "Move group " + group.name + " down");
        downBtn.addEventListener("click", function () {
            moveGroupByOffset(axisKey, groupIndex, 1);
        });

        const renameBtn = createEl("button", "btn btn-ghost", "Rename");
        renameBtn.type = "button";
        renameBtn.addEventListener("click", function () {
            openRenameGroupModal(axisKey, group.id, renameBtn);
        });

        const deleteBtn = createEl("button", "btn btn-ghost is-danger", "Delete");
        deleteBtn.type = "button";
        deleteBtn.addEventListener("click", function () {
            openDeleteGroupModal(axisKey, group.id, deleteBtn);
        });

        actions.append(upBtn, downBtn, renameBtn, deleteBtn);
        header.append(headerLeft, actions);

        card.addEventListener("dragover", function (e) {
            if (!state.dragState || state.dragState.axis !== axisKey) {
                return;
            }
            if (state.dragState.kind === "group" && state.dragState.groupId !== group.id) {
                e.preventDefault();
                card.classList.add("is-drag-target");
            }
        });
        card.addEventListener("dragleave", function (e) {
            if (!card.contains(e.relatedTarget)) {
                card.classList.remove("is-drag-target");
            }
        });
        card.addEventListener("drop", function (e) {
            if (!state.dragState || state.dragState.axis !== axisKey || state.dragState.kind !== "group") {
                return;
            }
            e.preventDefault();
            e.stopPropagation();
            const rect = card.getBoundingClientRect();
            const placeAfter = e.clientY >= rect.top + rect.height / 2;
            clearDropHighlights();
            reorderGroupToTarget(axisKey, state.dragState.groupId, group.id, placeAfter);
        });

        const dropzone = buildCommandsDropzone(axisKey, section, group.id, group.commandIds, card);
        card.append(header, dropzone);
        return card;
    }

    function buildTrayCard(axisKey, section, bucketId, title, subtitle, commandIds, isHiddenTray) {
        const card = createEl("section", isHiddenTray ? "tray-card is-hidden-tray" : "tray-card");
        card.dataset.axis = axisKey;
        card.dataset.bucket = bucketId;

        const header = createEl("div", "card-header");
        const headerLeft = createEl("div", "card-header-left");
        const titleWrap = createEl("div", "card-title-group");
        const titleRow = createEl("div", "card-title-row");
        titleRow.appendChild(createEl("h3", "card-title", title));
        titleRow.appendChild(createEl("span", "pill-count", String(commandIds.length)));
        titleWrap.appendChild(titleRow);
        titleWrap.appendChild(createEl("p", "card-subtitle", subtitle));
        headerLeft.appendChild(titleWrap);
        header.appendChild(headerLeft);

        const dropzone = buildCommandsDropzone(axisKey, section, bucketId, commandIds, card);
        card.append(header, dropzone);
        return card;
    }

    function buildCommandsDropzone(axisKey, section, bucketId, commandIds, cardEl) {
        const zone = createEl("div", "commands-dropzone");
        zone.dataset.axis = axisKey;
        zone.dataset.bucket = bucketId;

        if (commandIds.length === 0) {
            zone.appendChild(createEl("div", "empty-drop-hint", "Drop shortcuts here"));
        } else {
            commandIds.forEach(function (cmdId, index) {
                const cmd = state.commandsById.get(cmdId);
                if (cmd) {
                    zone.appendChild(buildCommandRow(axisKey, section, bucketId, commandIds, cmd, index));
                }
            });
        }

        zone.addEventListener("dragover", function (e) {
            if (!state.dragState || state.dragState.kind !== "command" || state.dragState.axis !== axisKey) {
                return;
            }
            e.preventDefault();
            if (e.dataTransfer) {
                e.dataTransfer.dropEffect = "move";
            }
            cardEl.classList.add("is-drag-target");
        });

        zone.addEventListener("dragleave", function (e) {
            if (!zone.contains(e.relatedTarget)) {
                cardEl.classList.remove("is-drag-target");
            }
        });

        zone.addEventListener("drop", function (e) {
            if (!state.dragState || state.dragState.kind !== "command" || state.dragState.axis !== axisKey) {
                return;
            }
            e.preventDefault();
            const draggedId = state.dragState.commandId;
            clearDropHighlights();
            moveCommandToBucket(axisKey, draggedId, bucketId, null, false);
        });

        return zone;
    }

    function buildCommandRow(axisKey, section, bucketId, bucketList, cmd, index) {
        const row = createEl("div", "command-row");
        row.draggable = true;
        row.dataset.axis = axisKey;
        row.dataset.bucket = bucketId;
        row.dataset.commandId = cmd.id;

        row.addEventListener("dragstart", function (e) {
            state.dragState = { kind: "command", axis: axisKey, commandId: cmd.id };
            row.classList.add("is-dragging");
            if (e.dataTransfer) {
                e.dataTransfer.effectAllowed = "move";
                e.dataTransfer.setData("text/plain", cmd.id);
            }
        });

        row.addEventListener("dragend", function () {
            row.classList.remove("is-dragging");
            clearDropHighlights();
            state.dragState = null;
        });

        row.addEventListener("dragover", function (e) {
            if (!state.dragState || state.dragState.kind !== "command" || state.dragState.axis !== axisKey) {
                return;
            }
            if (state.dragState.commandId === cmd.id) {
                return;
            }
            e.preventDefault();
            e.stopPropagation();
            const rect = row.getBoundingClientRect();
            const after = e.clientY >= rect.top + rect.height / 2;
            row.classList.toggle("drop-before", !after);
            row.classList.toggle("drop-after", after);
        });

        row.addEventListener("dragleave", function () {
            row.classList.remove("drop-before", "drop-after");
        });

        row.addEventListener("drop", function (e) {
            if (!state.dragState || state.dragState.kind !== "command" || state.dragState.axis !== axisKey) {
                return;
            }
            e.preventDefault();
            e.stopPropagation();
            const draggedId = state.dragState.commandId;
            if (draggedId === cmd.id) {
                clearDropHighlights();
                return;
            }
            const rect = row.getBoundingClientRect();
            const placeAfter = e.clientY >= rect.top + rect.height / 2;
            clearDropHighlights();
            moveCommandToBucket(axisKey, draggedId, bucketId, cmd.id, placeAfter);
        });

        const left = createEl("div", "command-left");
        const handle = createEl("span", "drag-handle", "⋮⋮");
        handle.setAttribute("aria-hidden", "true");

        const glyphSlot = createEl("span", "command-glyph-slot");
        glyphSlot.appendChild(buildCommandGlyphSvg(cmd));
        const meta = createEl("div", "command-meta");
        meta.appendChild(createEl("span", "command-name", cmd.name));
        if (cmd.shortcut) {
            meta.appendChild(createEl("kbd", "shortcut-kbd", cmd.shortcut));
        }
        left.append(handle, glyphSlot, meta);

        const controls = createEl("div", "command-controls");

        const upBtn = createEl("button", "btn btn-ghost btn-icon", "↑");
        upBtn.type = "button";
        upBtn.disabled = index === 0;
        upBtn.setAttribute("aria-label", "Move " + cmd.name + " up");
        upBtn.addEventListener("click", function () {
            moveCommandWithinBucket(axisKey, bucketId, index, -1);
        });

        const downBtn = createEl("button", "btn btn-ghost btn-icon", "↓");
        downBtn.type = "button";
        downBtn.disabled = index === bucketList.length - 1;
        downBtn.setAttribute("aria-label", "Move " + cmd.name + " down");
        downBtn.addEventListener("click", function () {
            moveCommandWithinBucket(axisKey, bucketId, index, 1);
        });

        const select = createEl("select", "move-select");
        select.setAttribute("aria-label", "Move " + cmd.name + " to group");

        for (const g of section.groups) {
            const opt = createEl("option", null, g.name);
            opt.value = g.id;
            opt.selected = bucketId === g.id;
            select.appendChild(opt);
        }

        const ungroupedOpt = createEl("option", null, "Ungrouped");
        ungroupedOpt.value = BUCKET_UNGROUPED;
        ungroupedOpt.selected = bucketId === BUCKET_UNGROUPED;
        select.appendChild(ungroupedOpt);

        const hiddenOpt = createEl("option", null, "Hidden");
        hiddenOpt.value = BUCKET_HIDDEN;
        hiddenOpt.selected = bucketId === BUCKET_HIDDEN;
        select.appendChild(hiddenOpt);

        select.addEventListener("change", function () {
            moveCommandToBucket(axisKey, cmd.id, select.value, null, false);
        });

        controls.append(upBtn, downBtn, select);
        row.append(left, controls);
        return row;
    }

    function clearDropHighlights() {
        const highlighted = document.querySelectorAll(".is-drag-target, .drop-before, .drop-after");
        highlighted.forEach(function (el) {
            el.classList.remove("is-drag-target", "drop-before", "drop-after");
        });
    }

    function getBucketArray(section, bucketId) {
        if (bucketId === BUCKET_UNGROUPED) {
            return section.ungroupedOrder;
        }
        if (bucketId === BUCKET_HIDDEN) {
            return section.hidden;
        }
        const group = section.groups.find(function (g) {
            return g.id === bucketId;
        });
        return group ? group.commandIds : null;
    }

    function removeCommandFromAxis(section, commandId) {
        section.ungroupedOrder = section.ungroupedOrder.filter(function (id) { return id !== commandId; });
        section.hidden = section.hidden.filter(function (id) { return id !== commandId; });
        for (const g of section.groups) {
            g.commandIds = g.commandIds.filter(function (id) { return id !== commandId; });
        }
    }

    function moveCommandToBucket(axisKey, commandId, targetBucketId, anchorCommandId, placeAfter) {
        const section = state.layout[axisKey];
        removeCommandFromAxis(section, commandId);

        const targetList = getBucketArray(section, targetBucketId);
        if (!targetList) {
            return;
        }

        if (anchorCommandId) {
            const anchorIdx = targetList.indexOf(anchorCommandId);
            if (anchorIdx !== -1) {
                const insertAt = placeAfter ? anchorIdx + 1 : anchorIdx;
                targetList.splice(insertAt, 0, commandId);
                commitLayoutChange();
                return;
            }
        }

        targetList.push(commandId);
        commitLayoutChange();
    }

    function moveCommandWithinBucket(axisKey, bucketId, index, offset) {
        const section = state.layout[axisKey];
        const list = getBucketArray(section, bucketId);
        if (!list) {
            return;
        }
        const nextIndex = index + offset;
        if (nextIndex < 0 || nextIndex >= list.length) {
            return;
        }
        const item = list.splice(index, 1)[0];
        list.splice(nextIndex, 0, item);
        commitLayoutChange();
    }

    function moveGroupByOffset(axisKey, index, offset) {
        const groups = state.layout[axisKey].groups;
        const nextIndex = index + offset;
        if (nextIndex < 0 || nextIndex >= groups.length) {
            return;
        }
        const moved = groups.splice(index, 1)[0];
        groups.splice(nextIndex, 0, moved);
        commitLayoutChange();
    }

    function reorderGroupToTarget(axisKey, draggedGroupId, targetGroupId, placeAfter) {
        if (draggedGroupId === targetGroupId) {
            return;
        }
        const groups = state.layout[axisKey].groups;
        const fromIdx = groups.findIndex(function (g) { return g.id === draggedGroupId; });
        if (fromIdx === -1) {
            return;
        }
        const moved = groups.splice(fromIdx, 1)[0];
        const toIdx = groups.findIndex(function (g) { return g.id === targetGroupId; });
        if (toIdx === -1) {
            groups.push(moved);
        } else {
            groups.splice(placeAfter ? toIdx + 1 : toIdx, 0, moved);
        }
        commitLayoutChange();
    }

    function generateGroupId() {
        const bytes = new Uint8Array(6);
        crypto.getRandomValues(bytes);
        let hex = "";
        for (const b of bytes) {
            hex += b.toString(16).padStart(2, "0");
        }
        return "g_" + hex;
    }

    function validateGroupName(axisKey, rawName, editingGroupId) {
        const trimmed = (rawName || "").trim();
        if (trimmed.length === 0) {
            return "Enter a group name.";
        }
        if (trimmed.length > state.maxGroupNameLength) {
            return "Group name must be " + state.maxGroupNameLength + " characters or fewer.";
        }
        for (let i = 0; i < trimmed.length; i++) {
            const ch = trimmed.charCodeAt(i);
            if (trimmed[i] === "<" || trimmed[i] === ">" || ch < 32 || ch === 127) {
                return "Group names cannot contain < or > or control characters.";
            }
        }
        const lower = trimmed.toLowerCase();
        for (const reserved of state.reservedNames) {
            if (reserved.toLowerCase() === lower) {
                return "“" + trimmed + "” is reserved.";
            }
        }
        const groups = state.layout[axisKey].groups;
        for (const g of groups) {
            if (g.id !== editingGroupId && g.name.toLowerCase() === lower) {
                return "A group named “" + g.name + "” already exists under " + axisLabelForKey(axisKey) + ".";
            }
        }
        return null;
    }

    function openModal(config, triggerEl) {
        state.lastFocusedBeforeModal = triggerEl || document.activeElement;
        state.modalAction = config;

        els.modalTitle.textContent = config.title;
        if (config.description) {
            els.modalDescription.textContent = config.description;
            els.modalDescription.classList.remove("hidden");
        } else {
            els.modalDescription.textContent = "";
            els.modalDescription.classList.add("hidden");
        }

        if (config.showInput) {
            els.modalInputGroup.classList.remove("hidden");
            els.modalNameInput.maxLength = state.maxGroupNameLength;
            els.modalNameInput.value = config.initialValue || "";
        } else {
            els.modalInputGroup.classList.add("hidden");
            els.modalNameInput.value = "";
        }

        els.modalError.textContent = "";
        els.modalError.classList.add("hidden");

        els.modalSubmitBtn.textContent = config.submitLabel;
        els.modalSubmitBtn.className = config.danger ? "btn btn-danger" : "btn btn-primary";

        els.modalBackdrop.classList.remove("hidden");
        if (config.showInput) {
            els.modalNameInput.focus();
            els.modalNameInput.select();
        } else {
            els.modalSubmitBtn.focus();
        }
    }

    function closeModal() {
        els.modalBackdrop.classList.add("hidden");
        state.modalAction = null;
        if (state.lastFocusedBeforeModal && typeof state.lastFocusedBeforeModal.focus === "function") {
            state.lastFocusedBeforeModal.focus();
        }
        state.lastFocusedBeforeModal = null;
    }

    function openCreateGroupModal(axisKey, triggerEl) {
        openModal({
            kind: "create",
            axisKey: axisKey,
            title: "New " + axisLabelForKey(axisKey) + " Group",
            description: null,
            showInput: true,
            initialValue: "",
            submitLabel: "Create",
            danger: false
        }, triggerEl);
    }

    function openRenameGroupModal(axisKey, groupId, triggerEl) {
        const group = state.layout[axisKey].groups.find(function (g) { return g.id === groupId; });
        if (!group) {
            return;
        }
        openModal({
            kind: "rename",
            axisKey: axisKey,
            groupId: groupId,
            title: "Rename Group",
            description: null,
            showInput: true,
            initialValue: group.name,
            submitLabel: "Save",
            danger: false
        }, triggerEl);
    }

    function openDeleteGroupModal(axisKey, groupId, triggerEl) {
        const group = state.layout[axisKey].groups.find(function (g) { return g.id === groupId; });
        if (!group) {
            return;
        }
        const count = group.commandIds.length;
        const detail = count === 0
            ? "Delete “" + group.name + "”?"
            : "Delete “" + group.name + "”? Its " + count + (count === 1 ? " shortcut" : " shortcuts") + " will move to Ungrouped.";
        openModal({
            kind: "delete",
            axisKey: axisKey,
            groupId: groupId,
            title: "Delete Group",
            description: detail,
            showInput: false,
            submitLabel: "Delete",
            danger: true
        }, triggerEl);
    }

    function openResetDefaultsModal(triggerEl) {
        openModal({
            kind: "reset",
            title: "Reset to Magnet Defaults",
            description: "Restore Magnet's default Horizontal and Vertical groups? Custom groups and Hidden assignments will be replaced.",
            showInput: false,
            submitLabel: "Reset",
            danger: true
        }, triggerEl);
    }

    function handleModalSubmit(e) {
        e.preventDefault();
        const action = state.modalAction;
        if (!action) {
            return;
        }

        if (action.kind === "create") {
            const err = validateGroupName(action.axisKey, els.modalNameInput.value, null);
            if (err) {
                els.modalError.textContent = err;
                els.modalError.classList.remove("hidden");
                return;
            }
            state.layout[action.axisKey].groups.push({
                id: generateGroupId(),
                name: els.modalNameInput.value.trim(),
                commandIds: []
            });
            closeModal();
            commitLayoutChange();
            return;
        }

        if (action.kind === "rename") {
            const err = validateGroupName(action.axisKey, els.modalNameInput.value, action.groupId);
            if (err) {
                els.modalError.textContent = err;
                els.modalError.classList.remove("hidden");
                return;
            }
            const group = state.layout[action.axisKey].groups.find(function (g) { return g.id === action.groupId; });
            if (group) {
                group.name = els.modalNameInput.value.trim();
            }
            closeModal();
            commitLayoutChange();
            return;
        }

        if (action.kind === "delete") {
            const section = state.layout[action.axisKey];
            const idx = section.groups.findIndex(function (g) { return g.id === action.groupId; });
            if (idx !== -1) {
                const removed = section.groups.splice(idx, 1)[0];
                for (const cmdId of removed.commandIds) {
                    if (!section.ungroupedOrder.includes(cmdId)) {
                        section.ungroupedOrder.push(cmdId);
                    }
                }
            }
            closeModal();
            commitLayoutChange();
            return;
        }

        if (action.kind === "reset") {
            if (state.seedLayout) {
                state.layout = cloneLayout(state.seedLayout);
            }
            closeModal();
            commitLayoutChange();
        }
    }

    function wireEvents() {
        els.addGroupHorizontal.addEventListener("click", function () {
            openCreateGroupModal("horizontal", els.addGroupHorizontal);
        });
        els.addGroupVertical.addEventListener("click", function () {
            openCreateGroupModal("vertical", els.addGroupVertical);
        });
        els.resetBtn.addEventListener("click", function () {
            openResetDefaultsModal(els.resetBtn);
        });
        els.errorBannerDismiss.addEventListener("click", clearError);
        els.modalCancelBtn.addEventListener("click", closeModal);
        els.modalForm.addEventListener("submit", handleModalSubmit);
        els.modalBackdrop.addEventListener("click", function (e) {
            if (e.target === els.modalBackdrop) {
                closeModal();
            }
        });
        document.addEventListener("keydown", function (e) {
            if (e.key === "Escape" && state.modalAction) {
                closeModal();
            }
        });
    }

    async function boot() {
        wireEvents();
        const ok = await initSession();
        if (!ok) {
            return;
        }
        const loaded = await loadInitialLayout();
        if (loaded) {
            pollForUpdates();
        }
    }

    boot();
})();
