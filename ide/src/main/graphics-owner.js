const { execFile } = require('node:child_process');

function graphicsOwnerEnvironment(window, environment = process.env) {
  const result = { ...environment };
  delete result.AXIOM_IDE_OWNER_HWND;
  if (!window || window.isDestroyed() || typeof window.getNativeWindowHandle !== 'function') return result;
  const handle = window.getNativeWindowHandle();
  if (!Buffer.isBuffer(handle) || ![4, 8].includes(handle.length)) return result;
  const value = handle.length === 8 ? handle.readBigUInt64LE() : BigInt(handle.readUInt32LE());
  if (value > 0n) result.AXIOM_IDE_OWNER_HWND = value.toString();
  return result;
}
// The helper inherits the launch context of the foreground Electron process.
// It checks the real foreground HWND and owner PID again inside Win32.
// Denial is normal when the user has switched away; execution still starts.
async function grantGraphicsForeground(window, child, { launch = execFile, platform = process.platform, ownerProcessId = process.pid, document, probe } = {}) {
  const hasFocus = () => window && !window.isDestroyed() && window.isFocused?.();
  if (platform !== 'win32' || !hasFocus()) return false;
  const hwnd = graphicsOwnerEnvironment(window, {}).AXIOM_IDE_OWNER_HWND;
  const validPid = pid => Number.isInteger(pid) && pid > 0 && pid < 0xffffffff;
  if (!hwnd || !validPid(ownerProcessId) || !validPid(child?.pid) || child.pid === ownerProcessId ||
      typeof child.spawnfile !== 'string' || !child.spawnfile) return false;
  // Do not infer language syntax in Electron. A project, import, unsupported
  // snapshot or unavailable host probe keeps the original conservative path.
  if (typeof probe === 'function' && typeof document?.sourceText === 'string' &&
      document.sourceText.length <= 262144 && document.projectFilePath == null &&
      (document.projectDocuments == null || (Array.isArray(document.projectDocuments) && document.projectDocuments.length === 0))) {
    try {
      if (await probe(document) === false) return false;
    } catch { /* a failed probe must not block foreground delegation */ }
    if (!hasFocus() || graphicsOwnerEnvironment(window, {}).AXIOM_IDE_OWNER_HWND !== hwnd) return false;
  }
  return new Promise(resolve => {
    try {
      launch(child.spawnfile, ['--grant-foreground', hwnd, String(ownerProcessId), String(child.pid)],
        { windowsHide: true, timeout: 3000 }, error => resolve(!error));
    } catch { resolve(false); }
  });
}

async function queryGraphicsCapability(backend, document) {
  const { documentId, documentRevision, sourceText, sourceFilePath, projectDocuments, projectFilePath } = document;
  const response = await backend.request('document.graphicsCapability',
    { documentId, documentRevision, sourceText, sourceFilePath, projectDocuments, projectFilePath }, undefined, 250);
  return response?.documentId === documentId && response?.documentRevision === documentRevision
    ? response.mayOpenGraphics : undefined;
}

module.exports = { graphicsOwnerEnvironment, grantGraphicsForeground, queryGraphicsCapability };
