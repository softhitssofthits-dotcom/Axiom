const { ipcMain, BrowserWindow, dialog } = require('electron');
const path = require('node:path');
const fs = require('node:fs');
const { pathToFileURL } = require('node:url');
const { randomUUID } = require('node:crypto');
const { BackendClient } = require('./backend-client');
const { sourceFingerprint } = require('./backend-fingerprint');
const { resolveHostPath } = require('./host-ensure');
const { ensureStandaloneRunner } = require('./standalone-ensure');
const { validateStandaloneOptions } = require('./standalone-options');
const { CanvasWindow } = require('./canvas-window');
const { sameSourceText } = require('./file-service');
const { portableRuntime } = require('./portable-runtime');
const { graphicsOwnerEnvironment, grantGraphicsForeground, queryGraphicsCapability } = require('./graphics-owner');
const { validateProjectDocuments } = require('./project-snapshots');
const { createBackendDiagnostics } = require('./backend-diagnostics');
let diagnostics;

let client;
let owner;
let sessionId;
let graphicsSessionId;
let closing;
let recovering;
let exportingBytecode = false;
const canvas = new CanvasWindow({
  acknowledge: (id, frameId) => id === graphicsSessionId ? getClient().request('graphics.ack', { frameId }, id) : Promise.resolve(),
  stop: id => id === sessionId ? getClient().request('execution.stop', {}, id) : Promise.resolve(),
  input: (id, data) => id === sessionId ? getClient().request('graphics.key', data, id) : Promise.resolve(),
  mouse: (id, data) => id === sessionId ? getClient().request('graphics.mouse', data, id) : Promise.resolve(),
});
const root = path.resolve(__dirname, '../../..');
const rendererUrl = pathToFileURL(path.join(root, 'ide/src/renderer/index.html')).href;
function checkSender(event) {
  const window = BrowserWindow.fromWebContents(event.sender);
  if (!window || window.isDestroyed() || event.senderFrame !== event.sender.mainFrame || event.senderFrame.url !== rendererUrl)
    throw new Error('Недопустимый отправитель команды IDE.');
  if (owner && owner !== event.sender && !owner.isDestroyed()) throw new Error('Служебный процесс принадлежит другому окну.');
  owner = event.sender;
}
function send(channel, payload) { if (owner && !owner.isDestroyed()) owner.send(channel, payload); }
function getClient() {
  if (client && !client.failure && !client.closed) return client;
  const executable = resolveHostPath(process.env, root).exe;
  client = new BackendClient({ executable, env: graphicsOwnerEnvironment(owner && BrowserWindow.fromWebContents(owner)),
    expectedFingerprint: portableRuntime(root)?.sourceFingerprint || sourceFingerprint(root) });
  client.on('event', message => {
    if (message.sessionId && message.sessionId !== sessionId) return;
    diagnostics?.record(message);
    if (message.event === 'graphics.diagnostics') return; // diagnostics are main-process only
    send('backend-event', message);
    if (message.event === 'execution.finished') sessionId = null;
  });
  client.on('frame', frame => {
    if (frame.header.sessionId !== graphicsSessionId) return;
    canvas.frame({ header: frame.header, pixels: frame.pixels });
  });
  client.on('fault', fault => { sessionId = null; graphicsSessionId = null; canvas.reset(); send('backend-fault', fault); });
  return client;
}
function setupBackendIpc(logger) {
  diagnostics = createBackendDiagnostics(logger);
  const handle = (name, action) => ipcMain.handle(name, async (event, ...args) => {
    checkSender(event);
    try { await recovering; return { ok: true, payload: await action(...args) }; }
    catch (error) { return { ok: false, error: { code: error.code || 'HOST_DISCONNECTED', message: error.message } }; }
  });
  handle('backend-ready', () => getClient().ready());
  handle('backend-project', (method,payload) => {
    if(!['project.open','project.create','project.save','project.entry','project.check'].includes(method)||!payload||typeof payload.path!=='string'||!path.isAbsolute(payload.path)) throw new Error('Некорректный запрос проекта.');
    return getClient().request(method,payload);
  });
  handle('backend-language-metadata', () => getClient().request('language.metadata'));
  handle('backend-document', async (method, snapshot) => {
    if (!['document.structure', 'document.compile', 'document.exportBytecode', 'document.exportExecutable', 'document.analyse', 'document.hover', 'document.navigation', 'document.format', 'document.editTransition', 'document.normalizeIdentifiers'].includes(method) ||
        !snapshot || typeof snapshot.sourceText !== 'string' || typeof snapshot.documentId !== 'string' ||
        !Number.isInteger(snapshot.documentRevision) || snapshot.documentRevision < 0 || snapshot.documentRevision > 2147483647 ||
        !validateProjectDocuments(snapshot.sourceFilePath,snapshot.projectDocuments,snapshot.documentId))
      throw new Error('Недопустимый запрос документа.');
    if(snapshot.navigationEntryPath!=null&&(
      !['document.navigation','document.analyse','document.compile'].includes(method)||typeof snapshot.navigationEntryPath!=='string'||!path.isAbsolute(snapshot.navigationEntryPath)||
      typeof snapshot.sourceFilePath!=='string'||path.dirname(path.resolve(snapshot.navigationEntryPath)).toLowerCase()!==path.dirname(path.resolve(snapshot.sourceFilePath)).toLowerCase()||
      path.extname(snapshot.navigationEntryPath).toLowerCase()!=='.axm'))throw new Error('Недопустимая точка входа навигации.');
    if (method === 'document.exportBytecode' || method === 'document.exportExecutable') {
      const executable = method === 'document.exportExecutable';
      const extension = executable ? '.exe' : '.axbc';
      const executableOptions = executable ? validateStandaloneOptions(snapshot.executableOptions, !!snapshot.projectFilePath) : undefined;
      if (!executable && snapshot.executableOptions !== undefined) throw new Error('Параметры EXE допустимы только для .exe.');
      if (sessionId || exportingBytecode) throw Object.assign(new Error('Компиляция сейчас недоступна.'), {code:'BUSY'});
      const source = snapshot.projectFilePath || snapshot.sourceFilePath;
      if (source != null && (typeof source !== 'string' || !path.isAbsolute(source) ||
          !['.axm','.axproj'].includes(path.extname(source).toLowerCase())))
        throw new Error('Недопустимый путь исходного документа.');
      const window = BrowserWindow.fromWebContents(owner);
      exportingBytecode = true;
      try {
        const defaultPath = source ? source.slice(0, -path.extname(source).length) + extension : 'program' + extension;
        const selected = await dialog.showSaveDialog(window, {defaultPath, filters:[{name:executable ? 'Windows EXE' : 'Axiom Bytecode',extensions:[extension.slice(1)]}]});
        if (selected.canceled || !selected.filePath)
          return {documentId:snapshot.documentId,documentRevision:snapshot.documentRevision,canceled:true};
        if (sessionId || !window || window.isDestroyed())
          throw Object.assign(new Error('Компиляция сейчас недоступна.'), {code:'BUSY'});
        if (!path.isAbsolute(selected.filePath) || path.extname(selected.filePath).toLowerCase() !== extension)
          throw new Error('Ожидался файл ' + extension + '.');
        if (executable) await ensureStandaloneRunner(root, resolveHostPath(process.env, root), {variant:executableOptions.runner});
        if (sessionId || window.isDestroyed()) throw Object.assign(new Error('Компиляция сейчас недоступна.'), {code:'BUSY'});
        return await getClient().request(method, {...snapshot,outputPath:selected.filePath,...(executable ? {executableOptions} : {})});
      } finally { exportingBytecode = false; }
    }
    return getClient().request(method, snapshot);
  });
  handle('backend-select-executable-icon', async () => {
    if (sessionId || exportingBytecode) throw Object.assign(new Error('Компиляция сейчас недоступна.'), {code:'BUSY'});
    const window = BrowserWindow.fromWebContents(owner);
    const selected = await dialog.showOpenDialog(window, {properties:['openFile'], filters:[{name:'Windows Icon',extensions:['ico']}]});
    if (selected.canceled || !selected.filePaths[0]) return null;
    const iconPath = selected.filePaths[0];
    validateStandaloneOptions({iconPath}, false);
    return iconPath;
  });
  handle('backend-select-bytecode', async () => {
    if (sessionId || exportingBytecode) throw Object.assign(new Error('Программа ещё выполняется.'), {code:'BUSY'});
    const window = BrowserWindow.fromWebContents(owner);
    const selected = await dialog.showOpenDialog(window, {properties:['openFile'], filters:[{name:'Axiom Bytecode',extensions:['axbc']}]});
    return selected.canceled ? null : selected.filePaths[0] || null;
  });
  handle('backend-start', async document => {
    if (exportingBytecode) throw Object.assign(new Error('Выполняется экспорт байт-кода.'), {code:'BUSY'});
    if (sessionId) throw Object.assign(new Error('Программа ещё выполняется.'), { code: 'BUSY' });
    const bytecode = typeof document?.bytecodeFilePath === 'string';
    if (bytecode) {
      if (!path.isAbsolute(document.bytecodeFilePath) || path.extname(document.bytecodeFilePath).toLowerCase() !== '.axbc' ||
          document.launchKind !== 'run' || !fs.statSync(document.bytecodeFilePath).isFile()) throw new Error('Ожидался файл .axbc.');
    } else {
      if (!document || typeof document.sourceFilePath !== 'string' || !path.isAbsolute(document.sourceFilePath) || typeof document.sourceText !== 'string' ||
          !Number.isSafeInteger(document.documentRevision) || document.documentRevision < 0 || typeof document.documentId !== 'string' ||
          !['run', 'debug'].includes(document.launchKind) ||
          !validateProjectDocuments(document.sourceFilePath,document.projectDocuments,document.documentId)) throw new Error('Некорректный снимок документа.');
      // Запуск должен соответствовать действительно сохранённому файлу.
      const saved = fs.readFileSync(document.sourceFilePath, 'utf8').replace(/^\uFEFF/, '');
      if (!sameSourceText(saved, document.sourceText)) throw new Error('Документ изменён после сохранения. Сохраните его перед запуском.');
    }
    canvas.reset();
    sessionId = randomUUID();
    graphicsSessionId = sessionId;
    const current = sessionId;
    diagnostics?.start(current, document.launchKind);
    try {
      const backend = getClient();
      const foregroundStarted = performance.now();
      const granted = await grantGraphicsForeground(BrowserWindow.fromWebContents(owner), backend.process, {
        document, probe: snapshot => queryGraphicsCapability(backend, snapshot)
      });
      diagnostics?.foreground(current, granted, performance.now() - foregroundStarted);
      if (client !== backend || sessionId !== current || backend.closed || backend.failure)
        throw Object.assign(new Error('Служебный процесс или сессия изменились до запуска.'), { code: 'HOST_DISCONNECTED' });
      await backend.request('execution.start', bytecode
        ? {bytecodeFilePath:document.bytecodeFilePath, launchKind:'run'}
        : { ...document, resourceBaseDirectory: path.dirname(document.sourceFilePath) }, current);
    }
    catch (error) { if (sessionId === current) sessionId = null; throw error; }
    return { sessionId: current };
  });
  handle('backend-stop', async id => {
    if (!sessionId || id !== sessionId) throw new Error('Указанная сессия уже завершена.');
    return getClient().request('execution.stop', {}, id);
  });
  handle('backend-key', async (id, data) => {
    if (id !== sessionId || !data || !['down', 'up', 'clear'].includes(data.action) ||
        (data.action !== 'clear' && (typeof data.key !== 'string' || !data.key.length || data.key.length > 32)) ||
        (data.text !== undefined && (typeof data.text !== 'string' || data.text.length > 32)))
      throw new Error('Недопустимое событие клавиатуры программы.');
    return getClient().request('graphics.key', data, id);
  });
  handle('backend-input', async (id, requestId, text) => {
    if (typeof text !== 'string' || typeof requestId !== 'string' || id !== sessionId) throw new Error('Недопустимый ввод.');
    return getClient().request('input.submit', { inputRequestId: requestId, text }, id);
  });
  handle('backend-debug', async (id, command, stopId) => {
    if (id !== sessionId || typeof stopId !== 'string' || !['continue', 'stepOver', 'stepInto', 'stepOut', 'stepBack'].includes(command))
      throw new Error('Недопустимая команда отладки.');
    return getClient().request('debug.' + command, { stopId }, id);
  });
  handle('backend-evaluate-watch', async (id, stopId, frameIndex, expression) => {
    if (!sessionId || id !== sessionId || typeof stopId !== 'string'
        || !Number.isInteger(frameIndex) || frameIndex < 0 || frameIndex > 2147483647
        || typeof expression !== 'string' || expression.length < 1 || expression.length > 512)
      throw new Error('Недопустимое выражение Watch.');
    return getClient().request('debug.evaluateWatch', {stopId, frameIndex, expression}, id);
  });
  handle('backend-inspect-frame', async (id, stopId, frameIndex) => {
    if (!sessionId || id !== sessionId || typeof stopId !== 'string' || !Number.isInteger(frameIndex) || frameIndex < 0 || frameIndex > 2147483647)
      throw new Error('Недопустимый кадр отладки.');
    return getClient().request('debug.inspectFrame', { stopId, frameIndex }, id);
  });
  handle('backend-inspect-children', async (id, stopId, frameIndex, kind, slot, path, offset) => {
    const isIndex = value => Number.isInteger(value) && value >= 0 && value <= 2147483647;
    if (!sessionId || id !== sessionId || typeof stopId !== 'string'
        || !isIndex(frameIndex) || !isIndex(slot) || !isIndex(offset)
        || !['parameter','local','capture','global','entryGlobal'].includes(kind)
        || !Array.isArray(path) || path.length > 16 || !path.every(isIndex))
      throw new Error('Недопустимый путь к значению.');
    return getClient().request('debug.inspectChildren', {stopId, frameIndex, kind, slot, path, offset}, id);
  });
  handle('backend-frame-ack', async (id, frameId) => {
    if (id !== sessionId || typeof frameId !== 'string') throw new Error('Устаревший кадр.');
    return getClient().request('graphics.ack', { frameId }, id);
  });
  handle('backend-output-ack', async (id, outputVersion) => {
    if (id !== sessionId || typeof outputVersion !== 'string') throw new Error('Устаревший вывод.');
    return getClient().request('output.ack', { outputVersion }, id);
  });
}
function closeBackend() { graphicsSessionId = null; canvas.reset(); if (!closing) closing = client?.close() || Promise.resolve(); return closing; }
function recoverBackend() {
  if (recovering) return recovering;
  sessionId = null; graphicsSessionId = null; canvas.reset();
  const previous = client;
  // Поздние события прежнего процесса не должны менять новую сессию.
  previous?.removeAllListeners('event'); previous?.removeAllListeners('frame'); previous?.removeAllListeners('fault');
  recovering = (previous?.close() || Promise.resolve()).finally(() => {
    if (client === previous) client = null;
    recovering = null;
  });
  return recovering;
}
async function writeLockedFile(payload) { await recovering; return getClient().request('file.save', payload); }
module.exports = { setupBackendIpc, closeBackend, recoverBackend, writeLockedFile };
