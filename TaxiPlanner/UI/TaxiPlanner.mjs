/*!
 * Cities: Skylines II UI Module
 *
 * Id: TaxiPlanner
 * Author: martin4444
 * Version: 0.1.0
 * Dependencies:
 */

// Hand-written UI module (no build step), like the author's other mods. The game provides React
// and its own UI libraries on window.
const React = window.React;
const api = window["cs2/api"];

// Must match TaxiAreaSystem.kGroup.
const kGroup = "TaxiPlanner";
const area$ = api.bindValue(kGroup, "area", null);
const noDepot$ = api.bindValue(kGroup, "noDepot", false);
const city$ = api.bindValue(kGroup, "city", null);
const standList$ = api.bindValue(kGroup, "standList", []);
const depotList$ = api.bindValue(kGroup, "depotList", []);

// Tells the game which depot or stand the mouse is over in a list, so the map shows its links.
const kNoEntity = { index: 0, version: 0 };
function hoverEntity(entity) {
    api.trigger(kGroup, "hoverEntity", entity || kNoEntity);
}


// The game's own panel look (header and content classes of its default panel theme), looked up when the
// module registers; plain colors if the game ever renames them.
let s_theme = null;
const kFallbackHeader = { backgroundColor: "rgba(24, 33, 51, 0.92)" };
const kFallbackContent = { backgroundColor: "rgba(42, 55, 83, 0.88)" };
const kAccent = "#4fb3e8";
const kDim = "rgba(255,255,255,0.65)";
const kCloseIcon = "data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAzMiAzMiIgd2lkdGg9IjMyIiBoZWlnaHQ9IjMyIj48cGF0aCBzdHJva2U9IiNmZmZmZmYiIHN0cm9rZS13aWR0aD0iNCIgc3Ryb2tlLWxpbmVjYXA9InJvdW5kIiBkPSJNNyA3IDI1IDI1TTI1IDcgNyAyNSIvPjwvc3ZnPg==";

// Traffic-light verdict colors: green = go, orange = slow, red = stop. Grey: too few calls to say.
// Text colors are softer than the bar colors: strong red text is hard to read on the blue-grey panel.
const kVerdictColors = { "-1": "#b4bcc8", "0": "#8ee58e", "1": "#ffbd6e", "2": "#ff9a90" };
const kGoodText = "#8ee58e";
const kWarn = "#ffbd6e";
const kBadText = "#ff9a90";
// Bars keep the strong colors.
const kGood = "#5fd35f";
const kBad = "#ff5b4f";

function pct(part, whole) {
    return whole > 0 ? Math.round(part * 100 / whole) + "%" : "-";
}

// Moving the pane by its title bar (for this session only).
function useDrag() {
    const [pos, setPos] = React.useState(null);
    const ref = React.useRef(null);
    const onMouseDown = (e) => {
        if (e.button !== 0 || !ref.current) return;
        const rect = ref.current.getBoundingClientRect();
        const dx = e.clientX - rect.left;
        const dy = e.clientY - rect.top;
        const move = (ev) => setPos({
            x: Math.max(0, Math.min(window.innerWidth - 120, ev.clientX - dx)),
            y: Math.max(0, Math.min(window.innerHeight - 40, ev.clientY - dy)),
        });
        const up = () => {
            document.removeEventListener("mousemove", move);
            document.removeEventListener("mouseup", up);
        };
        document.addEventListener("mousemove", move);
        document.addEventListener("mouseup", up);
        e.preventDefault();
    };
    const style = pos ? { left: pos.x + "px", top: pos.y + "px", right: "auto" } : null;
    return { ref, style, onMouseDown, reset: () => setPos(null) };
}

// Six small dots (2 x 3), the usual "you can drag this" handle (same as the author's Street Truck Ban window).
function Grip() {
    const dot = (k) => React.createElement("span", {
        key: k,
        style: { display: "block", width: "3rem", height: "3rem", borderRadius: "1.5rem", backgroundColor: "rgba(255, 255, 255, 0.55)", margin: "1.5rem" },
    });
    const col = (k) => React.createElement("span", { key: k, style: { display: "flex", flexDirection: "column" } }, [dot(k + "a"), dot(k + "b"), dot(k + "c")]);
    return React.createElement("span", { style: { display: "flex", marginRight: "8rem", opacity: 0.9 } }, [col("l"), col("r")]);
}

function Heading(props) {
    return React.createElement("div", {
        style: { marginTop: "10rem", marginBottom: "4rem", fontSize: "12rem", textTransform: "uppercase", letterSpacing: "1rem", color: kAccent },
    }, props.children);
}

// A label on the left, a value on the right.
function Row(props) {
    return React.createElement("div", { style: { display: "flex", fontSize: "13rem", lineHeight: 1.45 } },
        React.createElement("div", { style: { flex: 1, color: kDim } }, props.label),
        React.createElement("div", { style: { marginLeft: "12rem", color: props.color || "#ffffff" } }, props.value));
}

// A thin bar split in two: picked up (green) and gave up (red).
function SplitBar(props) {
    const total = props.a + props.b;
    if (total <= 0) return null;
    const a = props.a * 100 / total;
    return React.createElement("div", {
        style: { display: "flex", height: "8rem", borderRadius: "3rem", overflow: "hidden", margin: "4rem 0 2rem 0", backgroundColor: "rgba(255,255,255,0.08)" },
    },
        React.createElement("div", { style: { width: a + "%", backgroundColor: kGood } }),
        React.createElement("div", { style: { width: (100 - a) + "%", backgroundColor: kBad } }));
}

// The numbers shown in both panes (a box, or the whole city): verdicts, phone calls, waiting now, stands, depots.
function statsContent(area) {
    const verdictColor = kVerdictColors[String(area.verdict)] || "#ffffff";
    const content = [];

    content.push(React.createElement("div", {
        key: "verdict",
        style: { fontSize: "15rem", color: verdictColor, marginBottom: "2rem" },
    }, area.verdictText));
    if (area.standVerdict >= 0)
        content.push(React.createElement("div", {
            key: "sverdict",
            style: { fontSize: "15rem", color: kVerdictColors[String(area.standVerdict)] || "#ffffff", marginBottom: "2rem" },
        }, area.standVerdictText));

    content.push(React.createElement(Heading, { key: "h-calls" }, "Phone calls, last " + area.memory));
    content.push(React.createElement(Row, { key: "calls", label: "Calls", value: area.calls }));
    if (area.calls > 0) {
        content.push(React.createElement(SplitBar, { key: "split", a: area.served, b: area.gaveUp }));
        content.push(React.createElement(Row, { key: "served", label: "Got a taxi", value: area.served + " (" + pct(area.served, area.calls) + ")", color: kGoodText }));
        content.push(React.createElement(Row, { key: "gaveup", label: "Gave up", value: area.gaveUp + " (" + pct(area.gaveUp, area.calls) + ")", color: area.gaveUp > 0 ? kBadText : null }));
        if (area.served > 0) {
            content.push(React.createElement(Row, { key: "wait", label: "Average wait for a taxi", value: area.servedWait + " min" }));
            content.push(React.createElement(Row, { key: "longest", label: "Longest wait", value: area.longestServed + " min" }));
        }
    }

    content.push(React.createElement(Heading, { key: "h-now" }, "Waiting now"));
    if (area.waitingNow === 0) {
        content.push(React.createElement(Row, { key: "none", label: "Nobody phoning right now", value: "" }));
    } else {
        content.push(React.createElement(Row, { key: "now", label: "Phoning for a taxi", value: area.waitingNow }));
        content.push(React.createElement(Row, { key: "coming", label: "Taxi on its way", value: area.comingNow }));
        content.push(React.createElement(Row, { key: "notaxi", label: "No taxi yet", value: area.noTaxiNow, color: area.noTaxiNow > 0 ? kWarn : null }));
        content.push(React.createElement(Row, { key: "longnow", label: "Longest wait so far", value: area.longestNow + " min" }));
    }

    if (area.stands > 0) {
        content.push(React.createElement(Heading, { key: "h-stands" }, area.stands === 1 ? "Taxi stand" : area.stands + " taxi stands"));
        content.push(React.createElement(Row, { key: "sw", label: "People waiting", value: area.standWaiting }));
        content.push(React.createElement(Row, { key: "st", label: "Taxis at the stands", value: area.standTaxis }));
        content.push(React.createElement(Row, { key: "sa", label: "Recent average wait", value: area.standWait + " min" }));
    }

    if (area.callDepots > 0 || area.standDepots > 0) {
        content.push(React.createElement(Heading, { key: "h-depots" }, "Depots"));
        if (area.callDepots > 0)
            content.push(React.createElement(Row, {
                key: "dc", label: (area.callDepots === 1 ? "1 with a call centre" : area.callDepots + " with a call centre"),
                value: area.callOut + " / " + area.callFleet + " taxis out",
            }));
        if (area.standDepots > 0)
            content.push(React.createElement(Row, {
                key: "ds", label: (area.standDepots === 1 ? "1 stand-only" : area.standDepots + " stand-only"),
                value: area.standOut + " / " + area.standFleet + " taxis out",
            }));
    }

    return content;
}

function AreaPane() {
    const area = api.useValue(area$);
    const drag = useDrag();
    if (!area) return null;

    const content = statsContent(area);

    content.push(React.createElement("div", { key: "hint", style: { marginTop: "10rem", fontSize: "11rem", color: kDim } },
        "Drag a new box to count another area. Right click or Esc closes this."));

    const header = React.createElement("div", {
        onMouseDown: drag.onMouseDown,
        onDoubleClick: drag.reset,
        title: "Drag to move. Double-click to put it back.",
        className: s_theme && s_theme.header ? s_theme.header : undefined,
        style: Object.assign(s_theme && s_theme.header ? {} : kFallbackHeader, {
            display: "flex", alignItems: "center", padding: "8rem 12rem", borderRadius: "6rem 6rem 0 0", cursor: "grab",
        }),
    },
        React.createElement(Grip, null),
        React.createElement("div", {
            style: { flex: "1", textAlign: "center", fontSize: "16rem", textTransform: "uppercase", letterSpacing: "1rem", color: kAccent },
        }, "Taxis in this area"),
        React.createElement("img", {
            src: kCloseIcon,
            onMouseDown: (e) => e.stopPropagation(),
            onClick: () => api.trigger(kGroup, "closeArea"),
            style: { width: "16rem", height: "16rem", cursor: "pointer" },
        }));

    return React.createElement("div", {
        ref: drag.ref,
        style: Object.assign({
            position: "absolute", top: "120rem", right: "20rem", width: "340rem",
            color: "#ffffff", pointerEvents: "auto", display: "flex", flexDirection: "column",
        }, drag.style || {}),
    },
        header,
        React.createElement("div", {
            className: s_theme && s_theme.content ? s_theme.content : undefined,
            style: Object.assign(s_theme && s_theme.content ? {} : kFallbackContent, {
                padding: "10rem 12rem", borderRadius: "0 0 6rem 6rem",
            }),
        }, content));
}


// The game's own info view panel pieces (looked up when the module registers), so the city numbers look and
// fold like the rest of the panel, as in the author's Employers Info View.
const kPanels = "game-ui/game/components/infoviews/active-infoview-panel/";
let Label = null;
let Section = null;
let Space = null;

function cityRow(key, text, right, color) {
    const style = { paddingLeft: "12rem", textAlign: "right" };
    if (color) style.color = color;
    const value = React.createElement("span", { style: style }, right);
    return Label
        ? React.createElement(Label, { key: key, small: true, text: text, rightText: value })
        : React.createElement("div", { key: key, style: { display: "flex", justifyContent: "space-between" } }, text, value);
}

function cityHeading(key, text) {
    return Label
        ? React.createElement(Label, { key: key, text: text })
        : React.createElement("div", { key: key, style: { color: kAccent } }, text);
}

function verdictLine(key, color, text) {
    return React.createElement("div", { key: key, style: { color: color, fontSize: "14rem", lineHeight: 1.35, marginBottom: "4rem" } }, text);
}

// One taxi stand in the list: a status dot, its name (the street), and its numbers. Click to go there.
function StandListRow(props) {
    const r = props.row;
    const [hover, setHover] = React.useState(false);
    const dot = r.status === 2 ? kBad : r.status === 1 ? "#ffa53a" : kGood;
    const go = () => {
        api.trigger("selectedInfo", "selectEntity", r.entity);
        api.trigger("camera", "focusEntity", r.entity);
    };
    React.useEffect(() => () => hoverEntity(null), []);
    // Condensed, like a table: "5 wait · 0 taxi (+3) · 40m".
    const right = r.waiting + " wait \u00B7 " + r.taxis + " taxi" +
        (r.coming > 0 ? " (+" + r.coming + ")" : "") + " \u00B7 " + r.wait + "m";
    return React.createElement("div", {
        onClick: go,
        onMouseEnter: () => { setHover(true); hoverEntity(r.entity); },
        onMouseLeave: () => { setHover(false); hoverEntity(null); },
        style: {
            display: "flex", alignItems: "center", justifyContent: "space-between",
            padding: "3rem 6rem", borderRadius: "3rem", cursor: "pointer",
            backgroundColor: hover ? "rgba(79, 179, 232, 0.30)" : "transparent",
        },
    },
        // The name may shrink (cut off with "...") so the numbers on the right always stay visible.
        React.createElement("span", { style: { display: "flex", alignItems: "center", overflow: "hidden", flex: "1 1 0", minWidth: 0 } },
            React.createElement("span", {
                style: { display: "inline-block", width: "8rem", height: "8rem", borderRadius: "4rem", marginRight: "8rem", flexShrink: 0, backgroundColor: dot },
            }),
            React.createElement("span", { style: { flex: "1 1 auto", minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" } }, r.name)),
        React.createElement("span", { style: { paddingLeft: "10rem", flexShrink: 0, color: r.status === 2 ? kBadText : r.status === 1 ? kWarn : null } }, right));
}

// The list of taxi stands, below the map legend (so a long list never pushes the legend away), worst first.
function StandList() {
    const city = api.useValue(city$);
    const list = api.useValue(standList$) || [];
    if (!city || list.length === 0) return null;
    const behind = list.filter((r) => r.status === 2).length;
    const rows = [];
    rows.push(Label
        ? React.createElement(Label, { key: "title", text: "Taxi stands", rightText: behind > 0 ? behind + " falling behind" : String(list.length) })
        : React.createElement("div", { key: "title" }, "Taxi stands " + list.length));
    rows.push(React.createElement("div", {
        key: "list",
        style: { maxHeight: "300rem", overflowY: "auto", marginTop: "2rem" },
    }, list.map((r, i) => React.createElement(StandListRow, { key: "stand" + i, row: r }))));
    const tooltip = "Every taxi stand, worst first. Red dot: falling behind, people waiting and no taxi at the stand. " +
        "Orange: slow, a long recent wait. Green: fine. Numbers: \"wait\" people waiting now, \"taxi\" taxis lined up at the stand (+ on the way), " +
        "and the recent average wait in minutes. Hover a stand to see on the map which depots its taxis come from; " +
        "click to select it and move the camera there.";
    return Section
        ? React.createElement(Section, { disableFocus: true, tooltip: tooltip }, rows)
        : React.createElement("div", null, rows);
}

// One taxi depot in the list: a status dot, its name, and "out / fleet · free". Click to go there; hover to see
// on the map which stands its taxis are working.
function DepotListRow(props) {
    const r = props.row;
    const [hover, setHover] = React.useState(false);
    const dot = r.status === 2 ? kBad : r.status === 1 ? "#ffa53a" : kGood;
    const go = () => {
        api.trigger("selectedInfo", "selectEntity", r.entity);
        api.trigger("camera", "focusEntity", r.entity);
    };
    React.useEffect(() => () => hoverEntity(null), []);
    // Condensed: "12/12 out · 0 free · 3 st".
    const right = r.fleet <= 0 ? "not working"
        : r.out + "/" + r.fleet + " out · " + r.free + " free" + (r.stands > 0 ? " · " + r.stands + " st" : "");
    return React.createElement("div", {
        onClick: go,
        onMouseEnter: () => { setHover(true); hoverEntity(r.entity); },
        onMouseLeave: () => { setHover(false); hoverEntity(null); },
        style: {
            display: "flex", alignItems: "center", justifyContent: "space-between",
            padding: "3rem 6rem", borderRadius: "3rem", cursor: "pointer",
            backgroundColor: hover ? "rgba(79, 179, 232, 0.30)" : "transparent",
        },
    },
        React.createElement("span", { style: { display: "flex", alignItems: "center", overflow: "hidden", flex: "1 1 0", minWidth: 0 } },
            React.createElement("span", {
                style: { display: "inline-block", width: "8rem", height: "8rem", borderRadius: "4rem", marginRight: "8rem", flexShrink: 0, backgroundColor: dot },
            }),
            React.createElement("span", { style: { flex: "1 1 auto", minWidth: 0, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" } }, r.name)),
        React.createElement("span", { style: { paddingLeft: "10rem", flexShrink: 0, color: r.status === 2 ? kBadText : r.status === 1 ? kWarn : null } }, right));
}

function depotGroupHeading(key, text) {
    return React.createElement("div", { key: key, style: { color: kDim, fontSize: "13rem", padding: "4rem 6rem 1rem 6rem" } }, text);
}

// The list of taxi depots, below the stand list: call-centre depots first, then stand-only ones, worst first.
function DepotList() {
    const city = api.useValue(city$);
    const list = api.useValue(depotList$) || [];
    if (!city || list.length === 0) return null;
    const short = list.filter((r) => r.status === 2).length;
    const call = list.filter((r) => r.callCentre);
    const stand = list.filter((r) => !r.callCentre);
    const rows = [];
    rows.push(Label
        ? React.createElement(Label, { key: "title", text: "Taxi depots", rightText: short > 0 ? short + " with no taxi free" : String(list.length) })
        : React.createElement("div", { key: "title" }, "Taxi depots " + list.length));
    const inner = [];
    if (call.length > 0) {
        if (stand.length > 0) inner.push(depotGroupHeading("callHead", "With a call centre"));
        call.forEach((r, i) => inner.push(React.createElement(DepotListRow, { key: "call" + i, row: r })));
    }
    if (stand.length > 0) {
        if (call.length > 0) inner.push(depotGroupHeading("standHead", "Stand-only"));
        stand.forEach((r, i) => inner.push(React.createElement(DepotListRow, { key: "standd" + i, row: r })));
    }
    rows.push(React.createElement("div", { key: "list", style: { maxHeight: "260rem", overflowY: "auto", marginTop: "2rem" } }, inner));
    const tooltip = "Every taxi depot. \"out\": taxis on the road, out of the fleet it can run now. \"free\": taxis free for a new job " +
        "(parked, driving home empty, or at a stand with nobody waiting). \"st\": stands its taxis are working now. " +
        "Red dot: no taxi free, every one is carrying someone or on its way to a pickup. Orange: only a few free. Green: taxis to spare. " +
        "A call-centre depot with all its taxis out is normal; watch the free count. " +
        "Hover a depot to see its stands on the map; click to select it and move the camera there.";
    return Section
        ? React.createElement(Section, { disableFocus: true, tooltip: tooltip }, rows)
        : React.createElement("div", null, rows);
}

// Stand list and depot list together, below the map legend.
function BelowLegend() {
    return React.createElement(React.Fragment, null,
        React.createElement(StandList, { key: "stands" }),
        React.createElement(DepotList, { key: "depots" }));
}

// City-wide numbers, in the game's panel just above the map legend (only in the Taxi Planner view).
function CitySection() {
    const city = api.useValue(city$);
    const noDepot = api.useValue(noDepot$);
    if (!city) return null;
    const rows = [];
    const space = (k) => { if (Space) rows.push(React.createElement(Space, { key: k, small: true })); };

    // No taxi depot in the city yet: say so at the top of the panel (hidden once one is built).
    if (noDepot) {
        rows.push(React.createElement("div", { key: "nodepot", style: { marginBottom: "6rem" } },
            React.createElement("div", { style: { fontSize: "15rem", color: kAccent, marginBottom: "2rem" } }, "No taxi depot yet"),
            React.createElement("div", { style: { fontSize: "13rem", color: kDim, lineHeight: 1.4 } },
                "Build a taxi depot to start your taxi service. Add the Dispatch Center upgrade so people can phone for a taxi, or place taxi stands for a stand-only depot.")));
        space("s-nodepot");
    }

    rows.push(verdictLine("v1", kVerdictColors[String(city.verdict)] || "#ffffff", city.verdictText));
    if (city.standVerdict >= 0)
        rows.push(verdictLine("v2", kVerdictColors[String(city.standVerdict)] || "#ffffff", city.standVerdictText));
    space("s0");

    rows.push(cityHeading("hCalls", "Phone calls, last " + city.memory));
    rows.push(cityRow("calls", "Calls", String(city.calls)));
    if (city.calls > 0) {
        rows.push(cityRow("served", "Got a taxi", city.served + " (" + pct(city.served, city.calls) + ")", kGoodText));
        rows.push(cityRow("gaveup", "Gave up", city.gaveUp + " (" + pct(city.gaveUp, city.calls) + ")", city.gaveUp > 0 ? kBadText : null));
        if (city.served > 0) {
            rows.push(cityRow("wait", "Average wait for a taxi", city.servedWait + " min"));
            rows.push(cityRow("longest", "Longest wait", city.longestServed + " min"));
        }
    }
    space("s1");
    rows.push(cityRow("now", "Phoning for a taxi now", city.waitingNow + "  ·  " + city.noTaxiNow + " with no taxi yet",
        city.noTaxiNow > 0 ? kWarn : null));
    if (city.stands > 0) {
        space("s2");
        rows.push(cityRow("stands", city.stands === 1 ? "1 taxi stand" : city.stands + " taxi stands",
            city.standWaiting + " waiting  ·  " + city.standTaxis + " taxis  ·  recent wait " + city.standWait + " min"));
    }
    if (city.callDepots > 0 || city.standDepots > 0) {
        space("s3");
        if (city.callDepots > 0)
            rows.push(cityRow("dc", (city.callDepots === 1 ? "1 depot" : city.callDepots + " depots") + " with a call centre",
                city.callOut + " / " + city.callFleet + " taxis out"));
        if (city.standDepots > 0)
            rows.push(cityRow("ds", (city.standDepots === 1 ? "1 stand-only depot" : city.standDepots + " stand-only depots"),
                city.standOut + " / " + city.standFleet + " taxis out"));
    }

    const tooltip = "Taxi service in the whole city. Phone calls: everyone who phoned for a taxi in the period shown (the mod's memory, up to 6 in-game hours; it starts empty when a city loads), how many got a taxi and how long they waited. Stands: people waiting now, taxis at the stands, and the game's own average of recent waits (it fades slowly, so it stays high for a while after a crowd has been picked up). Depots: taxis out of the fleet each kind of depot can run now. Hold Ctrl and drag a box to see the same numbers for part of the city.";
    return Section
        ? React.createElement(Section, { disableFocus: true, tooltip: tooltip }, rows)
        : React.createElement("div", null, rows);
}

// Inserts `extra` just before the element whose className contains `cls` (the map legend block),
// cloning the elements on the way down. Returns { node, done }.
function insertBefore(node, cls, extra, after) {
    if (!node || typeof node !== "object" || !node.props) {
        return { node: node, done: false };
    }
    const isTarget = (c) => c && c.props && typeof c.props.className === "string" && c.props.className.indexOf(cls) >= 0;
    const children = node.props.children;
    if (Array.isArray(children)) {
        const at = children.findIndex(isTarget);
        if (at >= 0) {
            const list = children.slice();
            list.splice(after ? at + 1 : at, 0, extra);
            return { node: React.cloneElement(node, { children: list }), done: true };
        }
        for (let i = 0; i < children.length; i++) {
            const r = insertBefore(children[i], cls, extra, after);
            if (r.done) {
                const list = children.slice();
                list[i] = r.node;
                return { node: React.cloneElement(node, { children: list }), done: true };
            }
        }
    } else if (children && typeof children === "object") {
        if (isTarget(children)) {
            return { node: React.cloneElement(node, { children: after ? [children, extra] : [extra, children] }), done: true };
        }
        const r = insertBefore(children, cls, extra, after);
        if (r.done) {
            return { node: React.cloneElement(node, { children: r.node }), done: true };
        }
    }
    return { node: node, done: false };
}

// Folding the map legend (Taxi Planner view only), so the stand list below can have the room. Open at first;
// the choice is kept while the game runs.
let s_legendOpen = true;

function FoldArrow(props) {
    return React.createElement("div", {
        style: {
            width: "8rem", height: "8rem", borderRight: "2rem solid " + kAccent, borderBottom: "2rem solid " + kAccent,
            transform: props.open ? "rotate(45deg)" : "rotate(-45deg)", margin: "0 6rem 3rem 0",
        },
    });
}

function LegendFold(props) {
    const [open, setOpen] = React.useState(s_legendOpen);
    const toggle = () => { s_legendOpen = !open; setOpen(!open); };
    if (!open) {
        // Folded: just a title bar to open it again.
        return React.createElement("div", {
            onClick: toggle,
            className: props.legend.props.className,
            style: { display: "flex", alignItems: "center", justifyContent: "space-between", cursor: "pointer", pointerEvents: "auto" },
        },
            React.createElement("div", { style: { textTransform: "uppercase", padding: "6rem 0" } }, "Map legend"),
            React.createElement(FoldArrow, { open: false }));
    }
    // Open: the game's legend as it is, with the fold arrow over the right end of its title line.
    return React.createElement("div", { style: { position: "relative" } },
        props.legend,
        React.createElement("div", {
            onClick: toggle,
            title: "Fold the map legend",
            style: { position: "absolute", top: "0", right: "0", padding: "10rem 10rem", cursor: "pointer", pointerEvents: "auto" },
        }, React.createElement(FoldArrow, { open: true })));
}

// Replaces the element whose className contains `cls` with fn(element). Returns { node, done }.
function replaceTarget(node, cls, fn) {
    if (!node || typeof node !== "object" || !node.props) {
        return { node: node, done: false };
    }
    const isTarget = (c) => c && c.props && typeof c.props.className === "string" && c.props.className.indexOf(cls) >= 0;
    const children = node.props.children;
    if (Array.isArray(children)) {
        for (let i = 0; i < children.length; i++) {
            const c = children[i];
            const r = isTarget(c) ? { node: fn(c), done: true } : replaceTarget(c, cls, fn);
            if (r.done) {
                const list = children.slice();
                list[i] = r.node;
                return { node: React.cloneElement(node, { children: list }), done: true };
            }
        }
    } else if (children && typeof children === "object") {
        const r = isTarget(children) ? { node: fn(children), done: true } : replaceTarget(children, cls, fn);
        if (r.done) {
            return { node: React.cloneElement(node, { children: r.node }), done: true };
        }
    }
    return { node: node, done: false };
}

const register = (moduleRegistry) => {
    try {
        s_theme = moduleRegistry.get("game-ui/common/panel/themes/default.module.scss", "classes") || null;
    } catch (e) {
        console.log("[TaxiPlanner] Game panel theme not found, using plain colors: " + e);
    }
    try {
        Label = moduleRegistry.get(kPanels + "components/labels/labels.tsx", "InfoviewPanelLabel") || null;
        Section = moduleRegistry.get(kPanels + "components/sections/infoview-panel-section.tsx", "InfoviewPanelSection") || null;
        Space = moduleRegistry.get(kPanels + "components/infoview-panel-space.tsx", "InfoviewPanelSpace") || null;
        const classes = moduleRegistry.get(kPanels + "active-infoview-panel.module.scss", "classes");
        const legendClass = classes && classes.infomodesPanel;
        if (!legendClass) {
            console.warn("[TaxiPlanner] Info view panel layout not found; the city numbers are disabled.");
        } else {
            // The city numbers go into the game's panel, just before the map legend (Taxi Planner view only).
            moduleRegistry.extend(kPanels + "active-infoview-panel.tsx", "ActiveInfoviewPanel", (Original) => (props) => {
                const city = api.useValue(city$);
                const result = Original(props);
                if (!city || !result) return result;
                const withCity = insertBefore(result, legendClass, React.createElement(CitySection, { key: "taxi-city" })).node;
                const withList = insertBefore(withCity, legendClass, React.createElement(BelowLegend, { key: "taxi-stands" }), true).node;
                return replaceTarget(withList, legendClass, (legend) => React.createElement(LegendFold, { key: "taxi-legend", legend: legend })).node;
            });
        }
    } catch (e) {
        console.error("[TaxiPlanner] Could not add the city numbers:", e);
    }
    try {
        moduleRegistry.append("Game", AreaPane);

    } catch (e) {
        console.error("[TaxiPlanner] Could not add the area pane:", e);
    }
};

export default register;
