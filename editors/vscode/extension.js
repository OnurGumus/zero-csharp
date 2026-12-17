const vscode = require('vscode');
const { invoke } = require('./cli');

const help = {
  input: 'Read-only signed 32-bit integer. Defaults to 0.',
  text: 'Read-only string. Defaults to an empty string. Use text.length or text[i].',
  let: 'Bind a read-only value. Records use let.',
  var: 'Bind a mutable value. Assignments must keep the original type.',
  fn: 'Declare a function before the main rule. Takes up to four integers and returns an integer.',
  array: 'array(n) creates n zeroed integers. Its header costs one extra heap word.',
  Where: 'Where(x => x > 0) keeps matching integers. Finish the query with Sum, Count, Any or All.',
  Select: 'Select(x => x * 2) maps each integer to another integer in the same pass.',
  Sum: 'Sum() adds the integers with 32-bit wraparound. Sum(x => x * 2) sums a projection.',
  Count: 'Count() counts all remaining elements. Count(x => x > 0) counts matches.',
  Any: 'Any() tests for remaining elements. Any(x => x > 0) stops on the first match.',
  All: 'All(x => x > 0) stops on the first failure. An empty sequence returns true.',
  while: 'Repeat a block while its boolean condition is true. Each iteration consumes fuel.',
  scope: 'Release temporary arrays and strings at block exit. Use yield to keep one result.',
  yield: 'Finish a scope initializer or assignment with one value for the enclosing scope.',
  return: 'End the rule with an integer or string. Functions must return an integer.',
  await: 'Wait for an async function registered by an embedding application. Unavailable in standalone rules.'
};

function activate(context) {
  const { workspace, window, languages, commands } = vscode;
  const diagnostics = languages.createDiagnosticCollection('zeroscript');
  const output = window.createOutputChannel('ZeroScript');
  const checks = new Map();
  const runs = new Set();
  const config = doc => workspace.getConfiguration('zeroscript', doc.uri);

  function cancel(doc) {
    const task = checks.get(doc);
    if (!task) return;
    clearTimeout(task.timer);
    task.controller?.abort();
    checks.delete(doc);
  }

  function report(doc, result) {
    diagnostics.set(doc.uri, result.diagnostics.map(issue => {
      const start = doc.positionAt(issue.offset);
      const word = doc.getWordRangeAtPosition(start);
      const range = word?.start.isEqual(start) ? word :
        new vscode.Range(start, doc.positionAt(issue.offset + 1));
      const diagnostic = new vscode.Diagnostic(range, issue.message, vscode.DiagnosticSeverity.Error);
      diagnostic.source = 'ZeroScript';
      diagnostic.code = issue.code;
      return diagnostic;
    }));
  }

  async function check(doc, manual = false) {
    cancel(doc);
    if (!workspace.isTrusted || doc.isClosed || doc.languageId !== 'zeroscript') return;
    const task = { controller: new AbortController() };
    checks.set(doc, task);
    const version = doc.version;
    try {
      const result = await invoke(doc.getText(), null, task.controller.signal);
      if (checks.get(doc) !== task || doc.version !== version || doc.isClosed) return;
      report(doc, result);
      if (manual) {
        if (result.status === 'Ready') window.setStatusBarMessage('ZeroScript rule is valid', 3000);
        else await commands.executeCommand('workbench.actions.view.problems');
      }
      return result;
    } catch (error) {
      if (task.controller.signal.aborted) return;
      if (manual) window.showErrorMessage('ZeroScript: ' + error.message);
      else {
        const warning = new vscode.Diagnostic(new vscode.Range(0, 0, 0, 0),
          'Cannot check rule. ' + error.message, vscode.DiagnosticSeverity.Warning);
        warning.source = 'ZeroScript';
        diagnostics.set(doc.uri, [warning]);
      }
    } finally {
      if (checks.get(doc) === task) checks.delete(doc);
    }
  }

  function schedule(doc) {
    if (doc.languageId !== 'zeroscript') return;
    cancel(doc);
    diagnostics.delete(doc.uri);
    if (workspace.isTrusted && config(doc).get('liveChecks')) {
      checks.set(doc, { timer: setTimeout(() => check(doc), 300) });
    }
  }

  async function run(doc, prompt) {
    if (!workspace.isTrusted) return;
    let input = '0', text = '';
    if (prompt) {
      input = await window.showInputBox({
        title: 'ZeroScript • Integer input', value: input,
        validateInput: value => /^-?\d+$/.test(value) && +value >= -2147483648 && +value <= 2147483647
          ? undefined : 'Enter a signed 32-bit integer.'
      });
      if (input === undefined) return;
      text = await window.showInputBox({
        title: 'ZeroScript • Text input', placeHolder: 'Leave blank for an empty string',
        validateInput: value => value.includes('\0') ? 'Text cannot contain a null character.' : undefined
      });
      if (text === undefined || doc.isClosed) return;
    }
    const fuel = config(doc).get('fuel');
    const version = doc.version;
    const controller = new AbortController();
    runs.add(controller);
    try {
      const result = await invoke(doc.getText(), { input, text, fuel }, controller.signal);
      if (doc.isClosed || doc.version !== version || controller.signal.aborted) return;
      report(doc, result);
      output.clear();
      output.appendLine(workspace.asRelativePath(doc.uri));
      if (result.diagnostics.length) {
        const issue = result.diagnostics[0];
        output.appendLine(issue.code + ' at ' + issue.line + ':' + issue.column + '  ' + issue.message);
      } else {
        output.appendLine(result.status === 'Completed' ? 'Result  ' + JSON.stringify(result.value) : result.status);
        output.appendLine('Fuel  ' + result.fuelUsed + ' / ' + fuel + '    Heap  ' + result.heapWordsUsed + ' words');
      }
      output.show(true);
      return result;
    } catch (error) {
      if (!controller.signal.aborted) window.showErrorMessage('ZeroScript: ' + error.message);
    } finally {
      runs.delete(controller);
    }
  }

  function command(name, action) {
    return commands.registerCommand('zeroscript.' + name, () => {
      const doc = window.activeTextEditor?.document;
      if (doc?.languageId === 'zeroscript' && workspace.isTrusted) return action(doc);
    });
  }

  const refresh = () => workspace.textDocuments.forEach(schedule);
  context.subscriptions.push(
    diagnostics, output,
    command('check', doc => check(doc, true)),
    command('run', doc => run(doc, false)),
    command('runWithInputs', doc => run(doc, true)),
    languages.registerHoverProvider({ language: 'zeroscript', scheme: '*' }, {
      provideHover(doc, pos) {
        const range = doc.getWordRangeAtPosition(pos);
        if (!range) return;
        const word = doc.getText(range);
        if (Object.hasOwn(help, word)) return new vscode.Hover(help[word], range);
      }
    }),
    workspace.onDidOpenTextDocument(schedule),
    workspace.onDidChangeTextDocument(event => schedule(event.document)),
    workspace.onDidCloseTextDocument(doc => {
      cancel(doc);
      diagnostics.delete(doc.uri);
    }),
    workspace.onDidGrantWorkspaceTrust(refresh),
    workspace.onDidChangeConfiguration(event => {
      if (event.affectsConfiguration('zeroscript.liveChecks')) refresh();
    }),
    { dispose() {
      for (const doc of checks.keys()) cancel(doc);
      for (const controller of runs) controller.abort();
    } }
  );
  refresh();
}

module.exports = { activate };
