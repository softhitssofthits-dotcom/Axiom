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
  const { arrayType, declaration, declarationLine, nameBracket, splitTopLevel } = scan;
  const legend = { tokenTypes: ['variable', 'function', 'type', 'array', 'keyword'], tokenModifiers: ['readonly'] };
  // Категория имени в объявлении: массив — по скобке после имени или по типу.
  function declaredCategory(text) {
    const item = declaration(text);
    if (!item) return null;
    return {name: item.name.toUpperCase(), category: [nameBracket(text) || arrayType(item.type) ? 3 : 0, 0]};
  }
  function classify(source, tokenLines, symbols = []) {
    const lines = source.split(/\r\n|\r|\n/);
    const scopes = [new Map()];
    const scopeAt = []; const globals = scopes[0];
    const codeLines = lines.map((line, n) => {
      const tokens = tokenLines[n] || [];
      return tokens.map((t, k) => /^(comment|string)/.test(t.type) ? ' '.repeat((tokens[k + 1]?.offset || line.length) - t.offset) : line.slice(t.offset, tokens[k + 1]?.offset || line.length)).join('');
    });
    let scope = globals;
    codeLines.forEach((line, n) => {
      const found = declarationLine(line);
      const proc = found?.routine;
      if (proc) {
        globals.set(proc.name.toUpperCase(), [1, 0]); scope = new Map(); scopes.push(scope);
        for (const segment of splitTopLevel(proc.paramText || '')) {
          const item = declaredCategory(segment);
          if (item) scope.set(item.name, item.category);
        }
      }
      scopeAt[n] = scope;
      const variable = found?.variable;
      if (variable) {
        for (const segment of splitTopLevel(variable.text)) {
          const item = declaredCategory(segment);
          if (item) scope.set(item.name, [item.category[0], variable.kind === 'CONST' ? 1 : 0]);
        }
      }
      const type = found?.type; if (type) globals.set(type.toUpperCase(), [2, 0]);
      if (/^\s*END\s+(SUB|FUNCTION)\b/i.test(line)) scope = globals;
    });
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
        let category = scopeAt[n]?.get(match[0].toUpperCase()) || globals.get(match[0].toUpperCase()) || [0, 0];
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
