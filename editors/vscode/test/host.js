// Run in an isolated VS Code extension test host (see README.md).
const assert = require('node:assert/strict');
const vscode = require('vscode');

async function until(condition) {
  for (let i = 0; i < 100; i++) {
    if (condition()) return;
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  assert.fail('Timed out waiting for ' + condition);
}

exports.run = async () => {
  const { workspace, window, commands, languages } = vscode;
  const uri = vscode.Uri.parse('untitled:price.zs');
  const doc = await workspace.openTextDocument(uri);
  const editor = await window.showTextDocument(doc);
  const replace = text => editor.edit(edit =>
    edit.replace(new vscode.Range(doc.positionAt(0), doc.positionAt(doc.getText().length)), text));
  const errors = () => languages.getDiagnostics(uri).filter(d => d.source === 'ZeroScript');
  try {
    assert.equal(doc.languageId, 'zeroscript');
    assert.equal(workspace.isTrusted, true);
    await replace('let x = 42;\nreturn 2 + ;');
    await until(() => errors()[0]?.code === 'SyntaxError');
    assert.deepEqual([errors()[0].range.start.line, errors()[0].range.start.character], [1, 11]);
    await replace('return true + 1;');
    await until(() => errors()[0]?.code === 'TypeError');
    await replace('return 0 + ;');
    await replace('return 1 / 0;');
    const check = await commands.executeCommand('zeroscript.check');
    assert.equal(check.status, 'Ready');
    assert.equal(errors().length, 0);
    await replace('return input + 42;');
    const hovers = await commands.executeCommand('vscode.executeHoverProvider', uri, doc.positionAt(8));
    assert.ok(hovers.length > 0);
    const result = await commands.executeCommand('zeroscript.run');
    assert.equal(result.value, 42);
    assert.equal(result.fuelUsed, 4);
    assert.equal(result.heapWordsUsed, 0);
    assert.equal(errors().length, 0);
    console.log('PASS .zs detection, diagnostics, edits, check, hover and run');
  } finally {
    await window.showTextDocument(doc);
    await commands.executeCommand('workbench.action.revertAndCloseActiveEditor');
  }
};
