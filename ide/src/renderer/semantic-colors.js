// Axiom IDE — предварительная семантическая раскраска имён по форме объявления.
// Разбор объявлений общий с lang-features.js: source-scan.js подключается раньше.
(function(root, factory) {
  // Уже подключённый общий разбор предпочтительнее; иначе он загружается как модуль.
  const scan = root.AxiomSourceScan || (typeof module === 'object' && module.exports ? require('./source-scan.js') : undefined);
  const api = factory(scan);
  if (typeof module === 'object' && module.exports) module.exports = api;
  root.AxiomSemanticColors = api;
})(typeof window === 'undefined' ? globalThis : window, function(scan) {
  if (!scan) throw new Error('source-scan.js должен быть подключён раньше semantic-colors.js');
  const { routineScopes, scopeChain, arrayType, declaration, declarationLine, nameBracket, splitTopLevel, parseParams, parseVariables } = scan;
  const legend = { tokenTypes: ['variable', 'function', 'type', 'array', 'keyword'], tokenModifiers: ['readonly'] };
  // Категория имени в объявлении: массив — по скобке после имени или по типу.
  function declaredCategory(item) {
    if (!item) return null;
    return {name: item.name.toUpperCase(), category: [nameBracket(item.label || item.name) || arrayType(item.type) ? 3 : 0, 0]};
  }
  function classify(source, tokenLines, symbols = []) {
    const lines = source.split(/\r\n|\r|\n/);
    const codeLines = lines.map((line, n) => {
      const tokens = tokenLines[n] || [];
      return tokens.map((t, k) => /^(comment|string)/.test(t.type) ? ' '.repeat((tokens[k + 1]?.offset || line.length) - t.offset) : line.slice(t.offset, tokens[k + 1]?.offset || line.length)).join('');
    });
    const {root, at} = routineScopes(codeLines);
    const records = new Map();
    const record = frame => {
      if (!records.has(frame)) records.set(frame, {variables: new Map(), names: new Map()});
      return records.get(frame);
    };
    const declare = (frame, entry, lineNo, readonly = 0) => {
      const item = declaredCategory(entry);
      if (!item) return;
      const map = record(frame).variables;
      if (!map.has(item.name)) map.set(item.name, []);
      map.get(item.name).push({lineNo, category: [item.category[0], readonly]});
    };
    for (const frame of new Set(at)) if (frame.implicit) declare(frame,frame.implicit,frame.lineNo,frame.implicit.readonly ? 1 : 0);
    codeLines.forEach((line, n) => {
      const found = declarationLine(line), frame = at[n];
      if (!found) return;
      if (found.routine) {
        record(frame.parent || root).names.set(found.routine.name.toUpperCase(), [1, 0]);
        for (const parameter of parseParams(found.routine.paramText)) declare(frame, parameter, n + 1);
      }
      if (found.variable) {
        const variable = found.variable;
        const entries = variable.kind === 'DIM' ? parseVariables(variable.text)
          : splitTopLevel(variable.text).map(declaration).filter(Boolean);
        for (const entry of entries) declare(frame, entry, n + 1, variable.kind === 'CONST' ? 1 : 0);
      }
      if (found.type) record(root).names.set(found.type.toUpperCase(), [2, 0]);
    });
    const chains = at.map((frame, n) => scopeChain(frame, n + 1));
    function categoryAt(name, n) {
      const frame = at[n];
      if (frame && frame.lineNo === n + 1 && frame.kind !== 'TYPE' && frame.name.toUpperCase() === name) return [1, 0];
      for (const {frame: owner, before} of chains[n] || []) {
        const entries = records.get(owner);
        if (!entries) continue;
        const variable = entries.variables.get(name)?.findLast(item => item.lineNo <= before);
        if (variable) return variable.category;
        if (entries.names.has(name)) return entries.names.get(name);
      }
      return [0, 0];
    }
    const semanticSymbols = new Map(symbols.map(symbol => [symbol.start, symbol]));
    const lineStarts = []; let absolute = 0;
    for (const line of source.matchAll(/[^\r\n]*(?:\r\n|\r|\n|$)/g)) {
      if (line[0].length === 0) break;
      lineStarts.push(absolute); absolute += line[0].length;
    }
    const data = []; let previousLine = 0, previousStart = 0;
    tokenLines.forEach((tokens, n) => tokens.forEach((token, k) => {
      const start = token.offset; const end = tokens[k + 1]?.offset ?? lines[n].length;
      const tokenKind = token.type === 'keyword.axiom' ? 4 : /^identifier(?:\.axiom)?$/.test(token.type) ? 0 : -1;
      if (tokenKind < 0) return;
      for (const match of lines[n].slice(start, end).matchAll(/[A-Za-z_]\w*/g)) {
        const offset = start + match.index;
        let category = categoryAt(match[0].toUpperCase(), n);
        const symbol = semanticSymbols.get((lineStarts[n] || 0) + offset);
        if (symbol && symbol.length === match[0].length) {
          const kind = symbol.kind;
          category = ['function', 'sub'].includes(kind) ? [1, 0]
            : kind === 'userType' ? [2, 0]
            : symbol.arrayRank || arrayType(symbol.type) ? [3, 0]
            : [0, ['constant', 'errorVariable'].includes(kind) ? 1 : 0];
        }
        data.push(n - previousLine, n === previousLine ? offset - previousStart : offset, match[0].length,
          tokenKind === 4 ? 4 : category[0], tokenKind === 4 ? 0 : category[1]);
        previousLine = n; previousStart = offset;
      }
    }));
    return { data: new Uint32Array(data) };
  }
  return { legend, classify, arrayType };
});
