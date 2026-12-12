class ExecutionController {
  constructor(ide, api) {
    this.startEpoch = new window.RequestEpoch();
    this.stopEpoch = new window.RequestEpoch();
    this.debugEpoch = new window.RequestEpoch();
    this.frameEpoch = new window.RequestEpoch();
    this.watchExpressions = [];
    this.inputSubmission = null; this.outputLineCount = 0; this.clearedOutputLineCount = 0;
    this.ide = ide; this.api = api; this.sessionId = null; this.stopId = null;
    this.inputRequestId = null; this.inputTarget = null; this.inputRevision = 0; this.inputText = ''; this.inputPrompt = ''; this.outputText = ''; this.streamedOutputText = ''; this.pendingEvents = [];
    this.disposers = [api.onBackendEvent(message => this.event(message)),
      api.onBackendFault(fault => this.fault(fault.message))];
  }
  async start(file, launchKind = 'run', breakpoints = [], stopFirst = true, projectFilePath = this.ide.projectSession?.descriptor?.projectFilePath || null, bytecode = false) {
    this.inputSubmission = null;
    const ide = this.ide;
    const request = this.startEpoch.next();
    ide.running = true; this.starting = true; this.pendingStop = false; this.pendingEvents = []; this.clearedEmptyHistory = false; this.outputLineCount = 0; this.clearedOutputLineCount = 0; this.outputText = ''; this.streamedOutputText = ''; this.clearedOutputPrefix = ''; this.inputPrompt = ''; this.inputText = ''; this.inputRequestId = null; this.inputTarget = null; this.stopId = null; this.currentForEachItem = null; ide.setDebugCurrentElement?.(null);
    this.setInspection(null);
    this.canStepBack=false;this.callDepth=0;this.line=null;this.column=null;this.sourceFilePath=null;this.debugBusy=false;this.debugEpoch.next();this.stopEpoch.next();this.debugError=null;ide.trace?.clearMarker();ide.trace?.update();
    ide._stopRequested = false; ide.clearDiagnostics(); ide.showPanel(); ide.switchPanel('console');
    ide.setStatus(I18N.t('trace.preparing'));
    if (!ide.ensureConsole()) { ide.running = false; this.starting = false; this.startEpoch.next(); ide.trace?.finished(); return; }
    // Фокус консоли устанавливается до запуска: поздний focus может скрыть уже открытое окно программы.
    ide.term.reset(); ide.term.focus(); this.startedAt = performance.now();
    const document = bytecode ? null : ide.openFiles.get(file);
    const project=bytecode ? null : ide.openFiles.captureProject?.(file);
    const snapshot = this.sourceSnapshot = { documentId: document?.documentId ?? null, sourceText: document?.model.getValue() ?? null, file, bytecode,
      documents:project?.documents || [] };
    let response;
    try {
      response = await this.api.startExecution(bytecode ? {bytecodeFilePath:file, launchKind:'run'} : { documentId: document.documentId,
        documentRevision: document.revision, sourceText: snapshot.sourceText, sourceFilePath: file,
        projectDocuments:snapshot.documents,
        projectFilePath,
        launchKind, breakpointLines: breakpoints,
        sourceBreakpoints: launchKind === 'debug' ? [...ide.openFiles].flatMap(([path,entry]) =>
          path.startsWith('untitled') ? [] : (ide.trace?.entries?.(entry.model) ?? (ide.trace?.lines?.(entry.model) || []).map(line=>({line}))).map(point=>({sourceFilePath:path,...point}))) : [],
        stopBeforeFirstInstruction: launchKind === 'debug' && stopFirst });
    } catch (error) {
      if (this.startEpoch.isCurrent(request)) this.fault(error?.message || I18N.t('status.runStartFailed'));
      return;
    }
    if (!this.startEpoch.isCurrent(request)) return;
    this.startEpoch.next();
    this.starting = false;
    if (!response.ok) { this.fault(response.error?.message || I18N.t('status.runStartFailed')); return; }
    this.sessionId = response.payload.sessionId;
    for (const event of this.pendingEvents) this.event(event);
    this.pendingEvents = [];
    if (this.pendingStop && this.sessionId) await this.stop();
    if(this.stopId) ide.editor.focus();
  }
  event(message) {
    if (this.starting) { this.pendingEvents.push(message); return; }
    if (!this.sessionId || message.sessionId !== this.sessionId) return;
    const payload = message.payload;
    this.acceptSourceDocuments(payload.sourceDocuments);
    switch (message.event) {
      case 'execution.state':
        this.ide.setStatus(I18N.t(({Compiling:'trace.compiling',Running:'status.running',WaitingForInput:'trace.waiting',Paused:'trace.running'})[payload.state] || 'trace.running'));
        break;
      case 'output.append': case 'output.replace':
        if (message.event === 'output.replace') this.clearedOutputPrefix = '';
        // Снимок INPUT может опережать таймер вывода. append относится только
        // к опубликованному потоку, а не к уже полученному полному снимку.
        this.streamedOutputText = message.event === 'output.append' ? this.streamedOutputText + payload.text : payload.text;
        const publishedLineCount = payload.outputLineCount ?? (this.streamedOutputText ? this.streamedOutputText.split(/\r?\n/).length : 0);
        if (message.event === 'output.replace' || !this.outputText.startsWith(this.streamedOutputText) ||
            (this.outputText === this.streamedOutputText && publishedLineCount > this.outputLineCount)) {
          this.outputText = this.streamedOutputText;
          this.outputLineCount = publishedLineCount;
          this.renderOutput();
        }
        // A late append already covered by the INPUT snapshot must still be acknowledged,
        // but resetting xterm again would destroy the user's selection.
        this.api.acknowledgeOutput(this.sessionId, payload.outputVersion); break;
      case 'input.request':
        this.inputSubmission = null;
        this.inputRevision++;
        this.inputRequestId = payload.inputRequestId; this.inputText = ''; this.inputPrompt = payload.prompt;
        this.inputTarget = payload.target || 'console';
        this.outputText = payload.outputText; this.outputLineCount = payload.outputLineCount ?? (payload.outputText ? payload.outputText.split(/\r?\n/).length : 0); this.renderOutput();
        if (this.inputTarget !== 'screen') {
          if (this.ide.settings?.bottomPanelTab === 'variables') this.ide.switchPanel('console');
          this.ide.term.focus();
        }
        break;
      case 'input.completed': {
        const active = payload.inputRequestId === this.inputRequestId;
        const submitted = this.inputSubmission?.id === payload.inputRequestId && this.inputSubmission.sessionId === this.sessionId;
        if (!active && !submitted) break;
        this.inputSubmission = null;
        this.inputRequestId = null; this.inputPrompt = ''; this.inputText = ''; this.inputTarget = null;
        // Отправленная строка уже показана в консоли; её заменит снимок службы.
        if (active) this.renderOutput();
        this.ide.setStatus(I18N.t('status.running'));
        break;
      }
      case 'debug.paused':
        this.debugEpoch.next();this.debugBusy=false;
        this.debugError=payload.breakpointConditionError ? I18N.t('trace.conditionError',payload.breakpointConditionError.expression,payload.breakpointConditionError.message) : null;
        // Защита открытия закрытой зависимости сравнивает именно новую остановку.
        // Публикуем её до mark: иначе корректное чтение отменяется как устаревшее.
        this.stopId = payload.stopId; this.canStepBack = payload.canStepBack;
        this.setInspection(payload.variables ?? null, payload.callFrames ?? []);
        this.currentForEachItem = payload.forEachItem || null; this.ide.setDebugCurrentElement?.(this.currentForEachItem);
        this.callDepth=payload.callDepth;this.line=payload.line;this.column=payload.column;this.sourceFilePath=payload.sourceFilePath;this.ide.trace?.mark(payload);
        this.outputText = payload.outputText; this.outputLineCount = payload.outputLineCount ?? (payload.outputText ? payload.outputText.split(/\r?\n/).length : 0); this.renderOutput();
        this.ide.setStatus(this.debugError || I18N.t('trace.paused',payload.line ?? '—'));
        if (payload.line && !this.ide.trace?.mark) { this.ide.editor.revealLineInCenter(payload.line); this.ide.editor.setPosition({ lineNumber: payload.line, column: payload.column || 1 }); }
        this.ide.editor.focus(); break;
      case 'graphics.surface':
        this.surface = payload;
        if (payload.kind === 'screen' && payload.state !== 'closed') this.ide.setStatus(I18N.t('status.screenWindow'));
        break;
      case 'graphics.error': this.fault(payload.message); break;
      case 'execution.finished':
        this.inputSubmission = null;
        this.debugEpoch.next();this.debugBusy=false;this.debugError=null;
        this.inputRequestId = null; this.inputTarget = null; this.inputPrompt = ''; this.inputText = '';
        this.currentForEachItem = null; this.ide.setDebugCurrentElement?.(null);
        this.setInspection(null);
        this.outputText = payload.outputText; this.outputLineCount = payload.outputLineCount ?? (payload.outputText ? payload.outputText.split(/\r?\n/).length : 0); this.renderOutput();
        this.ide.running = false; this.inputRequestId = null; this.stopId = null; this.sessionId = null;
        this.ide.setStatus(I18N.t(({Succeeded:'status.finished',Cancelled:'status.stopped',CompilationFailed:'trace.compileFailed',RuntimeFailed:'trace.runtimeFailed'})[payload.status] || 'trace.failed'));
        if (payload.diagnostics?.length) {
          const snapshot = this.sourceSnapshot;
          const entry = snapshot && [...this.ide.openFiles.values()].find(entry => entry.documentId === snapshot.documentId);
          const file = entry?.path || snapshot?.file || this.ide._runFile;
          this.ide.applyDiagnostics(payload.diagnostics.map(d => {
            const origin=this.snapshotForFile(d.sourceFilePath || snapshot?.file);
            const current=origin && [...this.ide.openFiles.values()].find(entry=>entry.documentId===origin.documentId);
            return {...d,file:current?.path || d.sourceFilePath || file,executionSnapshot:origin, artifactOnly:!!snapshot?.bytecode,
              col:d.column,severity:'error'};
          }), false, file);
          this.ide.switchPanel('diagnostics');
        }
        I18N.setText(document.getElementById('status-execution-time'),'trace.elapsed',Math.round(performance.now() - this.startedAt));
        this.ide.focusEditor(); break;
    }
    if(message.event==='execution.finished') this.ide.trace?.finished();
    else this.ide.trace?.update();
  }
  snapshotForFile(file) {
    const snapshot=this.sourceSnapshot;
    if(!snapshot) return null;
    const key=value=>String(value||'').replace(/\//g,'\\').toLowerCase();
    if(!file || key(file)===key(snapshot.file)) return snapshot;
    const document=snapshot.documents?.find(document=>key(document.sourceFilePath)===key(file));
    return document ? {documentId:document.documentId,sourceText:document.sourceText,file:document.sourceFilePath} : null;
  }
  acceptSourceDocuments(sources) {
    if(!this.sourceSnapshot || !Array.isArray(sources) || !sources.length) return;
    const key=value=>String(value||'').replace(/\//g,'\\').toLowerCase();
    const documents=[...(this.sourceSnapshot.documents || [])];
    for(const source of sources) {
      if(key(source.sourceFilePath)===key(this.sourceSnapshot.file)) continue;
      const index=documents.findIndex(document=>key(document.sourceFilePath)===key(source.sourceFilePath));
      const document={...(index<0 ? {documentId:null,documentRevision:null} : documents[index]),...source};
      if(index<0) documents.push(document); else documents[index]=document;
    }
    this.sourceSnapshot.documents=documents;
  }
  clearConsole() {
    this.clearedOutputPrefix = this.outputText || ''; this.clearedOutputLineCount = this.outputLineCount;
    this.clearedEmptyHistory = !this.outputText && this.outputLineCount > 0;
    this.renderOutput();
  }
  renderOutput() {
    if (!this.ide.term) return;
    // Снимок службы консоли разделяет завершённые строки, но не содержит
    // завершающего перевода строки. Следующий INPUT начинается новой строкой.
    const fullHistory = this.outputText || '';
    const prefix = this.clearedOutputPrefix || '';
    if (prefix && !fullHistory.startsWith(prefix)) this.clearedOutputPrefix = '';
    let history = prefix && fullHistory.startsWith(prefix)
      ? fullHistory.slice(prefix.length).replace(/^\r?\n/, '') : fullHistory;
    if (this.clearedEmptyHistory) history = history.replace(/^\r?\n/, '');
    const hasHistory = history.length > 0 || this.outputLineCount > (this.clearedOutputLineCount || 0);
    // Ввод принадлежит окну SCREEN: приглашение рисует само окно, и в консоли
    // его быть не должно.
    const pending = this.inputRequestId && this.inputTarget !== 'screen' ? this.inputPrompt + this.inputText : '';
    const separator = pending && hasHistory ? '\n' : '';
    const text = history + separator + pending;
    // write() асинхронен: синхронный reset() не удаляет ожидающие записи.
    // RIS сбрасывает терминал внутри той же очереди перед новым снимком.
    this.ide.term.write('\x1bc' + text.replace(/\r?\n/g, '\r\n'));
  }
  async input(data) {
    if (data === '\u0003') { await this.stop(); return; }
    // Пока SCREEN активен, ответ принимает только его окно.
    if (this.inputTarget === 'screen') return;
    if (!this.inputRequestId) return;
    for (const character of data) {
      if (character === '\r' || character === '\n') {
        const id = this.inputRequestId; const text = this.inputText;
        const sessionId = this.sessionId, revision = this.inputRevision;
        const submission = this.inputSubmission = { sessionId, id, text, prompt: this.inputPrompt, target: this.inputTarget };
        this.inputRequestId = null; this.inputText = ''; this.inputPrompt = ''; this.inputTarget = null; this.ide.term.write('\r\n');
        this.ide.setStatus(I18N.t('trace.waiting'));
        let result;
        try { result = await this.api.submitInput(sessionId, id, text); }
        catch (error) { result = { ok: false, error: { message: error?.message || I18N.t('status.inputFailed') } }; }
        if (this.inputSubmission !== submission || this.sessionId !== sessionId || this.inputRevision !== revision || (this.inputRequestId && this.inputRequestId !== id)) return;
        this.inputSubmission = null;
        if (!result.ok) {
          this.inputRequestId = id; this.inputText = text; this.inputPrompt = submission.prompt; this.inputTarget = submission.target;
          this.renderOutput();
          if (this.inputTarget !== 'screen') this.ide.term.focus();
          this.ide.setStatus(result.error?.message || I18N.t('status.inputFailed'));
        }
        break;
      } else if (character === '\x7f' || character === '\b') {
        if (this.inputText.length) {
          this.inputText = [...this.inputText].slice(0, -1).join('');
          // Один символ может занимать две ячейки, объединяться с предыдущим
          // или находиться за переносом строки. Восстанавливаем точный снимок.
          this.renderOutput();
        }
      } else if (!/[\u0000-\u001f]/.test(character)) { this.inputText += character; this.ide.term.write(character); }
    }
  }
  async stop() {
    if (this.starting) { this.pendingStop = true; return true; }
    if (!this.sessionId) return !this.ide.running;
    const sessionId = this.sessionId, snapshot = this.sourceSnapshot, request = this.stopEpoch.next();
    this.debugError=null;
    let result;
    try { result = await this.api.stopExecution(sessionId); }
    catch (error) { result = { ok: false, error: { message: error?.message || I18N.t('status.stopFailed') } }; }
    if (!this.stopEpoch.isCurrent(request)) return false;
    this.stopEpoch.next();
    if (this.sessionId !== sessionId) return !this.ide.running && this.sourceSnapshot===snapshot;
    if (!result.ok) {
      this.ide._stopRequested=false;
      this.debugError=result.error?.message || I18N.t('status.stopFailed');
      this.ide.trace?.update();this.ide.setStatus(this.debugError);
      return false;
    }
    return true;
  }
  setInspection(view, frames = []) {
    this.frameEpoch.next();
    this.callFrames = frames;
    this.frameError = null;
    this.setVariables(view);
  }
  setVariables(view) {
    this.variables = view ?? null;
    this.ide.setDebugVariables?.(this.variables, this.callFrames || [], this.frameError);
  }
  async evaluateDebugWatch(view, expression) {
    if (!this.stopId || this.debugBusy || view !== this.variables) return null;
    const sessionId = this.sessionId, stopId = this.stopId, request = this.frameEpoch.current;
    let result;
    try {
      result = await this.api.evaluateDebugWatch(sessionId, stopId, view.frameIndex ?? 0, expression);
    } catch (error) { result = {ok:false,error:{message:error?.message}}; }
    if (this.sessionId !== sessionId || this.stopId !== stopId || view !== this.variables
        || !this.frameEpoch.isCurrent(request)) return null;
    return result;
  }
  async inspectDebugChildren(view, kind, slot, path, offset) {
    if (!this.stopId || this.debugBusy || view !== this.variables) return null;
    const sessionId = this.sessionId, stopId = this.stopId, request = this.frameEpoch.current;
    let result;
    try {
      result = await this.api.inspectDebugChildren(sessionId, stopId, view.frameIndex ?? 0, kind, slot, path, offset);
    } catch (error) { result = {ok:false,error:{message:error?.message}}; }
    if (this.sessionId !== sessionId || this.stopId !== stopId || view !== this.variables
        || !this.frameEpoch.isCurrent(request)) return null;
    return result;
  }
  async selectDebugFrame(frameIndex) {
    if (!this.stopId || this.debugBusy || !this.callFrames?.some(frame => frame.index === frameIndex)) return;
    const sessionId = this.sessionId, stopId = this.stopId, request = this.frameEpoch.next();
    this.frameError = null;
    if (frameIndex === (this.variables?.frameIndex ?? 0)) { this.setVariables(this.variables); return; }
    let result;
    try { result = await this.api.inspectDebugFrame(sessionId, stopId, frameIndex); }
    catch (error) { result = {ok:false,error:{message:error?.message}}; }
    if (this.sessionId !== sessionId || this.stopId !== stopId || !this.frameEpoch.isCurrent(request)) return;
    const view = result?.payload?.variables;
    if (result?.ok && view?.frameIndex === frameIndex) this.setVariables(view);
    else {
      this.frameError = result?.error?.message || I18N.t('debug.frames.failed');
      this.setVariables(this.variables);
    }
  }
  async debug(command) {
    if (!this.stopId || !this.sessionId) return;
    const stopId = this.stopId, line = this.line, column = this.column, sourceFilePath = this.sourceFilePath;
    const currentForEachItem = this.currentForEachItem;
    const variables = this.variables, callFrames = this.callFrames;
    const sessionId = this.sessionId, request = this.debugEpoch.next();
    this.debugError=null;
    this.stopId = null;
    this.currentForEachItem = null; this.ide.setDebugCurrentElement?.(null);
    this.setInspection(null);
    this.debugBusy=true;this.ide.trace?.clearMarker();this.ide.trace?.update();
    this.ide.setStatus(I18N.t('trace.running'));
    let result;
    try { result = await this.api.debugCommand(sessionId, command, stopId); }
    catch (error) { result = { ok: false, error: { message: error?.message || I18N.t('status.debugFailed') } }; }
    if (this.sessionId !== sessionId || !this.debugEpoch.isCurrent(request)) return;
    this.debugEpoch.next();
    if (!result.ok) {
      this.stopId = stopId;this.debugError=result.error?.message || I18N.t('status.debugFailed');
      this.currentForEachItem = currentForEachItem; this.ide.setDebugCurrentElement?.(currentForEachItem);
      this.debugBusy=false;
      this.setInspection(variables, callFrames);
      this.ide.trace?.mark({stopId,line,column,sourceFilePath});
      this.ide.setStatus(this.debugError);
    }
    this.debugBusy=false;this.ide.trace?.update();
  }
  fault(message) {
    this.inputSubmission = null;
    this.debugEpoch.next();this.stopEpoch.next();this.debugBusy=false;this.debugError=null;
    this.startEpoch.next(); this.starting = false; this.pendingStop = false; this.pendingEvents = [];
    this.ide.running = false; this.sessionId = null; this.stopId = null; this.inputRequestId = null;
    this.currentForEachItem = null; this.ide.setDebugCurrentElement?.(null);
    this.setInspection(null);
    this.ide.showIdeProblem('status.runFailed', message); this.ide.setStatus(I18N.t('trace.failed'));
    this.ide.trace?.finished();
  }
}
window.ExecutionController = ExecutionController;
