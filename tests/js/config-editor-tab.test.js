const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const editorPath = path.join(
    __dirname,
    "../../src/FindJobHelper.WebUi/wwwroot/config-editor.js",
);
const editorSource = fs.readFileSync(editorPath, "utf8");
const exportedEditorSource = editorSource.replace(
    "window.ConfigEditor = { takeover, saveIfDirty };",
    "window.ConfigEditor = { takeover, saveIfDirty, handleTab };",
);

assert.notEqual(
    exportedEditorSource,
    editorSource,
    "test hook should match the editor source",
);

const window = {};
vm.runInNewContext(exportedEditorSource, { window, fetch() {} });

test("Tab accepts an active completion without inserting a tab", () => {
    let dispatchCount = 0;
    const target = {
        dispatch() {
            dispatchCount += 1;
        },
    };
    const CM = {
        acceptCompletion(receivedTarget) {
            assert.equal(receivedTarget, target);
            return true;
        },
    };

    assert.equal(window.ConfigEditor.handleTab(target, CM), true);
    assert.equal(dispatchCount, 0);
});

test("Tab replaces the current selection with a literal tab when no completion is active", () => {
    let doc = "before selected after";
    let selection = { from: 7, to: 15 };
    const target = {
        state: {
            get doc() {
                return doc;
            },
            get selection() {
                return { main: selection };
            },
            replaceSelection(insert) {
                return { insert, selection };
            },
        },
        dispatch(transaction) {
            const { from, to } = transaction.selection;
            doc = `${doc.slice(0, from)}${transaction.insert}${doc.slice(to)}`;
            const cursor = from + transaction.insert.length;
            selection = { from: cursor, to: cursor };
        },
    };
    const CM = { acceptCompletion: () => false };

    assert.equal(window.ConfigEditor.handleTab(target, CM), true);
    assert.equal(doc, "before \t after");
    assert.deepEqual(selection, { from: 8, to: 8 });
});
