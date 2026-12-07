// Keep diagnostic events out of the renderer; do not log source or program output.
const fields = ['tickMs','eventName','windowHandle','nativeMessage','virtualKey','scanCode','extended','contextAlt',
  'shift','ctrl','alt','foreground','keyboardLayout','handlerDurationMs','mouseButtons'];
const renderFields = ['pendingCommands','requestedFrames','supersededFrames','renderedFrames','lastRenderTickMs','lastRenderDurationMs'];
const surfaceFields = ['kind','state','logicalWidth','logicalHeight','windowHandle','windowVisible','graphicsDriver','smooth'];
function select(object, keys) {
  return Object.fromEntries(keys.filter(k => ['number','string','boolean'].includes(typeof object?.[k]) || object?.[k] === null)
    .map(k => [k, object[k]]));
}
function createBackendDiagnostics(logger) {
  let lastSurface;
  function log(event, data) {
    try { logger?.info(event, data); } catch { /* Logging must not interrupt execution. */ }
  }
  return {
    start(sessionId, launchKind) {
      lastSurface = undefined;
      log('backend.execution.request', { sessionId, launchKind });
    },
    foreground(sessionId, granted, elapsedMs) {
      log('backend.execution.foreground', {sessionId, granted:granted === true, elapsedMs});
    },
    record(message) {
      const sessionId = message.sessionId, p = message.payload || {};
      if (!sessionId) return;
      if (message.event === 'graphics.diagnostics') {
        for (const entry of (Array.isArray(p.entries) ? p.entries.slice(0,128) : [])) {
          log('backend.graphics.diagnostic', { sessionId, ...select(entry,fields),
            render: select(entry?.render,renderFields) });
        }
        if (Number.isSafeInteger(p.dropped) && p.dropped > 0)
          log('backend.graphics.dropped', { sessionId, dropped:p.dropped });
      } else if (message.event === 'graphics.surface') {
        const surface = select(p,surfaceFields);
        const key = JSON.stringify([sessionId,surface]);
        if (lastSurface !== key) {
          lastSurface = key;
          log('backend.graphics.surface', { sessionId,...surface });
        }
      } else if (message.event === 'execution.state') {
        log('backend.execution.state', { sessionId,...select(p,['state']) });
      } else if (message.event === 'execution.finished') {
        log('backend.execution.finished', { sessionId,...select(p,['status','durationMilliseconds','actualEngine']) });
      }
    },
  };
}
module.exports = { createBackendDiagnostics };
