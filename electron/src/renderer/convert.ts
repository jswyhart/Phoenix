// The file converter, as on Windows (an optional collection tab, settings → display → collection tabs): copies of
// songs, or the sound of videos, in another format, made with VLC's own encoders. The list itself lives in the helper.
import { call, host, isMac, on } from "./api";
import { Page, shell } from "./shell";
import { menuHooks } from "./songs";
import { h, pill, textBtn } from "./ui";

interface Job { source: string; name: string; target: string; targetName: string; state: string; message: string; progress: number }
export interface ConvertState { formats: { key: string; name: string }[]; format: string; folder: string; busy: boolean; status: string; jobs: Job[] }
export interface ConvertPage extends Page { state(): ConvertState | null; add(paths: string[]): Promise<ConvertState> }

const inputs = ["mp3", "m4a", "m4b", "aac", "wma", "flac", "wav", "ogg", "opus", "mp4", "m4v", "wmv", "avi", "mov", "mkv", "mpg", "mpeg", "webm"];

export function convertPage(): ConvertPage {
  let st: ConvertState | null = null;
  const format = h("select.box", { style: { width: "240px" } });
  format.onchange = async () => paint(await call<ConvertState>("converter.set", { format: format.value }));
  const folder = h("span.dim", { style: { marginRight: "14px" } });
  const go = pill("CONVERT", async () => paint(await call<ConvertState>("converter.run")));
  const stop = pill("STOP", async () => paint(await call<ConvertState>("converter.stop")));
  go.title = "Converts the files in the list that are still waiting";
  stop.title = "Stops after the file being converted (that one is left out)";
  const status = h("div.statusline", { style: { margin: "10px 0 6px 0" } });
  const list = h("div", { style: { margin: "4px 28px 20px 0" } });
  const addFiles = pill("ADD FILES…", async () => {
    const files = await host.openFiles("Choose songs or videos to convert", [{ name: "Songs and videos", extensions: inputs }, { name: "All files", extensions: ["*"] }]);
    if (files.length > 0) await add(files);
  });
  const addFolder = pill("ADD A FOLDER…", async () => {
    const folders = await host.pickFolders("Choose a folder of songs or videos to convert");
    if (folders.length > 0) await add(folders);
  });
  const clear = pill("CLEAR THE LIST", async () => {
    try { paint(await call<ConvertState>("converter.clear")); } catch (e: any) { status.textContent = String(e.message ?? e); }
  });
  addFolder.title = "Every song and video in a folder and the folders inside it";
  clear.title = "Takes the files out of this list (nothing is deleted)";

  // no heading of its own: the tab above already says "converter"
  const el = h("div.page", { style: { margin: "14px 0 0 8px" } },
    h("div.note", { style: { marginRight: "28px" } }, "Makes copies of songs, or of the sound of videos, in another format. The originals stay as they are, and the copies keep their tags and cover. " +
      `Add files with the buttons, by dragging them here from ${isMac ? "Finder" : "your file manager"}, or with Convert… on a song, album or artist's menu.`),
    h("div", { style: { display: "flex", flexWrap: "wrap", rowGap: "6px" } }, addFiles, addFolder, clear),
    h("div.label", { style: { marginTop: "18px" } }, "FORMAT"), format,
    h("div.label", { style: { marginTop: "16px" } }, "SAVE THE COPIES"),
    h("div", { style: { display: "flex", alignItems: "center", flexWrap: "wrap" } }, folder,
      textBtn("choose a folder…", async () => {
        const f = await host.pickFolders("Choose where the converted copies go");
        if (f.length > 0) paint(await call<ConvertState>("converter.set", { folder: f[0] }));
      }),
      h("span", { style: { width: "14px" } }),
      textBtn("next to the originals", async () => paint(await call<ConvertState>("converter.set", { folder: "" })))),
    h("div", { style: { display: "flex", marginTop: "16px" } }, go, stop),
    status,
    h("div", { style: { overflowY: "auto", minHeight: "0", flex: "1 1 0" } }, list));

  // files dropped from Finder or the file manager
  el.addEventListener("dragover", e => { e.preventDefault(); if (e.dataTransfer) e.dataTransfer.dropEffect = "copy"; });
  el.addEventListener("drop", e => {
    e.preventDefault();
    e.stopPropagation();
    const files = [...(e.dataTransfer?.files ?? [])].map(f => host.pathOf(f)).filter(p => p !== "");
    if (files.length > 0) void add(files);
  });

  const describe = (j: Job) => j.state === "converting" ? "converting…"
    : j.state === "done" ? `done → ${j.targetName}`
    : j.state === "failed" ? `couldn't convert: ${j.message}`
    : j.state === "stopped" ? "stopped" : "waiting";

  function paint(s: ConvertState) {
    st = s;
    if (format.options.length !== s.formats.length) format.replaceChildren(...s.formats.map(f => h("option", { value: f.key }, f.name)));
    format.value = s.format;
    folder.textContent = s.folder === "" ? "next to each original" : shortPath(s.folder);
    folder.title = s.folder;
    go.disabled = s.busy || !s.jobs.some(j => j.state === "waiting" || j.state === "stopped");
    stop.disabled = !s.busy;
    clear.disabled = s.busy;
    status.textContent = s.status;
    list.replaceChildren(...(s.jobs.length === 0 ? [h("div.dim", { style: { marginTop: "8px" } }, "Nothing to convert yet.")] : s.jobs.map(j =>
      // the file's name, then how it's going: a bar while it converts, and "show" beside the finished copy
      h("div", { style: { display: "flex", alignItems: "center", gap: "16px", padding: "3px 0" } },
        h("div", { style: { flex: "0 1 520px", minWidth: "0", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }, title: j.source }, j.name),
        j.state === "converting" ? h("div.convbar", { style: { width: "120px", height: "4px", background: "var(--bg-alt, rgba(128,128,128,.2))", flex: "none" } },
          h("div", { style: { width: `${Math.round(Math.min(1, Math.max(0, j.progress)) * 100)}%`, height: "100%", background: "var(--accent)" } })) : null,
        h(j.state === "failed" ? "div.statusline" : j.state === "waiting" || j.state === "stopped" ? "div.dim" : "div",
          { style: { flex: "0 1 auto", minWidth: "0", margin: "0", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }, title: describe(j) }, describe(j)),
        j.state === "done" ? textBtn("show", () => void host.reveal(j.target)) : null))));
  }

  async function add(paths: string[]) {
    const s = await call<ConvertState>("converter.add", { paths });
    paint(s);
    return s;
  }

  on("converter", (s: ConvertState) => paint(s));
  return {
    el,
    shown: async () => paint(await call<ConvertState>("converter.state")),
    state: () => st,
    add,
  };
}

/** "Convert…" on the song menus while the converter tab is on: the songs go to its list, and it comes into view. */
/** A long folder shortened in the middle: the start and the last two folders ("/Users/…/Music/Converted"). */
export function shortPath(path: string, max = 60) {
  if (path.length <= max) return path;
  const sep = path.includes("\\") ? "\\" : "/";
  const parts = path.split(sep);
  return parts.length <= 3 ? path : [parts[0] || "", "…", parts[parts.length - 2], parts[parts.length - 1]].join(sep);
}

export function installConvertMenu(navigate: (page: string) => void) {
  menuHooks.convert = (ids, label) => (shell.tabs.tabs.some(t => t.key === "converter" && t.on) ? {
    label,
    action: async () => {
      const r = await call<{ added: number }>("converter.addSongs", { ids: await ids() });
      navigate("converter");
      if (r.added === 0) shell.setStatus(`only songs stored on this ${isMac ? "Mac" : "computer"} can be converted`);
    },
  } : null);
}
