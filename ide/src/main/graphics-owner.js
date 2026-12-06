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
async function grantGraphicsForeground(window, child, { launch = execFile, platform = process.platform, ownerProcessId = process.pid } = {}) {
  if (platform !== 'win32' || !window || window.isDestroyed() || !window.isFocused?.()) return false;
  const hwnd = graphicsOwnerEnvironment(window, {}).AXIOM_IDE_OWNER_HWND;
  const validPid = pid => Number.isInteger(pid) && pid > 0 && pid < 0xffffffff;
  if (!hwnd || !validPid(ownerProcessId) || !validPid(child?.pid) || child.pid === ownerProcessId ||
      typeof child.spawnfile !== 'string' || !child.spawnfile) return false;
  return new Promise(resolve => {
    try {
      launch(child.spawnfile, ['--grant-foreground', hwnd, String(ownerProcessId), String(child.pid)],
        { windowsHide: true, timeout: 3000 }, error => resolve(!error));
    } catch { resolve(false); }
  });
}

module.exports = { graphicsOwnerEnvironment, grantGraphicsForeground };
