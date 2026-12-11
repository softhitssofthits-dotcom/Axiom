// The installed IDE must not invoke an SDK; a checkout may prepare a runner on demand.
const fs = require('node:fs');
const path = require('node:path');
const { execFile } = require('node:child_process');
const { promisify } = require('node:util');
const { createHash } = require('node:crypto');
const { sourceFingerprint } = require('./backend-fingerprint');
const { runnerNames } = require('./standalone-options');

async function ensureStandaloneRunner(root, resolved, opts = {}) {
  const variant = opts.variant ?? 'standard';
  if (typeof variant !== 'string' || !Object.hasOwn(runnerNames, variant)) throw new Error('Неизвестный шаблон автономного EXE.');
  const runner = path.join(path.dirname(resolved.exe), runnerNames[variant]);
  if (resolved.overridden) {
    if (!fs.existsSync(runner)) throw new Error('В поставке отсутствует шаблон автономного EXE.');
    return runner;
  }
  const stampPath = runner + '.stamp.json';
  const script = path.join(root, 'scripts/build-standalone.ps1');
  const hash = createHash('sha256').update(sourceFingerprint(root)).update(variant);
  for (const file of [script, path.join(root, 'scripts/reserve-standalone-pe.ps1'), path.join(root, 'src/Axiom.Standalone/app.manifest')])
    hash.update(fs.readFileSync(file));
  const fingerprint = hash.digest('hex');
  try {
    const stamp = JSON.parse(fs.readFileSync(stampPath, 'utf8'));
    if (stamp.fingerprint === fingerprint && fs.statSync(runner).size === stamp.size) return runner;
  } catch { /* missing or stale */ }
  const build = opts.build || (async () => promisify(execFile)('powershell.exe',
    ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', script, '-Output', runner, ...(variant === 'compressed' ? ['-Compress'] : [])],
    { cwd: root, windowsHide: true, timeout: 240000, maxBuffer: 8 * 1024 * 1024 }));
  await build(runner, variant);
  const size = fs.statSync(runner).size;
  if (size <= 56) throw new Error('Не удалось подготовить шаблон автономного EXE.');
  fs.writeFileSync(stampPath, JSON.stringify({ fingerprint, size }));
  return runner;
}
module.exports = { ensureStandaloneRunner };
