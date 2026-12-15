const { execFile } = require('node:child_process');
const path = require('node:path');

// Use the packaged interpreter for both operations. The editor buffer is
// passed on stdin, including for files that haven't been saved yet.
function invoke(source, options, signal) {
  const args = ['--roll-forward', 'Major', path.join(__dirname, 'bin', 'ZeroScript.Cli.dll'),
    options ? 'run' : 'check', '-', '--json'];
  if (options) {
    args.push('--input', String(options.input), '--text', options.text, '--fuel', String(options.fuel));
  }
  return new Promise((resolve, reject) => {
    const child = execFile('dotnet', args, { cwd: __dirname, timeout: 10000, signal },
      (error, stdout, stderr) => {
        // Exit 1 is a normal compiler or interpreter diagnostic.
        if (error && (error.code !== 1 || !stdout)) {
          const reason = error.code === 'ENOENT' ? 'Install .NET 8 or later and put dotnet on PATH.'
            : stderr.trim() || error.message;
          reject(new Error(reason));
          return;
        }
        try {
          resolve(JSON.parse(stdout));
        } catch {
          reject(new Error('The ZeroScript CLI did not return a JSON result.'));
        }
      });
    child.stdin.on('error', error => {
      // The process callback reports launch failures and cancellation.
      if (error.code !== 'EPIPE' && !signal?.aborted) reject(error);
    });
    // One excess unit lets the compiler report its length limit.
    child.stdin.end(source.slice(0, 4097), 'utf8');
  });
}

module.exports = { invoke };
