const vscode = require('vscode');
const { previews } = require('./preview');

exports.activate = context => {
  const changed = new vscode.EventEmitter();
  let rows = [], generation = 0, activeSession;
  const provider = {
    onDidChangeTreeData: changed.event,
    getTreeItem: item => item,
    getChildren(row) {
      if (!row) return rows;
      const children = row.items.map((description, index) => ({ label: '[' + index + ']', description }));
      if (row.items.length < row.length) children.push({ label: '… ' + (row.length - row.items.length) + ' more' });
      return children;
    }
  };
  function display(values) {
    rows = values.map(({ name, summary, type, length, items }) => ({
      label: name, description: summary + '  ·  ' + type + '  length ' + length,
      tooltip: name + '  ' + type + '  length ' + length + '\n' + summary,
      collapsibleState: items.length ? vscode.TreeItemCollapsibleState.Collapsed : vscode.TreeItemCollapsibleState.None,
      length, items
    }));
    changed.fire();
    vscode.commands.executeCommand('setContext', 'zeroWasm.hasPreviews', !!rows.length);
  }
  async function update() {
    const current = ++generation;
    const frame = vscode.debug.activeStackItem;
    activeSession = frame?.session;
    if (frame?.frameId == null || frame.session.type !== 'pwa-chrome' ||
        !vscode.workspace.getConfiguration('zeroWasm').get('previews')) {
      if (rows.length) display([]);
      return;
    }
    const request = (command, args) => {
      if (current !== generation) throw Error('Frame changed');
      return frame.session.customRequest(command, args);
    };
    try {
      const values = await previews(request, frame.frameId);
      if (current === generation) display(values);
    } catch {
      if (current === generation) display([]);
    }
  }
  context.subscriptions.push(changed,
    vscode.window.registerTreeDataProvider('zeroWasm.values', provider),
    // The focused frame can outlive the pause when Continue is sent by
    // the adapter. Discard any outstanding memory reads immediately.
    vscode.debug.registerDebugAdapterTrackerFactory('pwa-chrome', {
      createDebugAdapterTracker(session) {
        return { onDidSendMessage(message) {
          if (session.id !== activeSession?.id) return;
          if (message.event === 'continued' || message.event === 'terminated' ||
              (message.command === 'continue' && message.success)) {
            ++generation;
            if (rows.length) display([]);
          }
        }};
      }
    }),
    vscode.debug.onDidChangeActiveStackItem(update),
    vscode.workspace.onDidChangeConfiguration(e => { if (e.affectsConfiguration('zeroWasm')) update(); })
  );
  update();
};
