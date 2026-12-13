// Common lexical boundaries for Monaco and the HTML manual. The C# Lexer
// remains the authority for language semantics and diagnostics.
(function(root) {
  'use strict';
  const numeric = [
    [/&H[0-9a-fA-F]+(?![a-zA-Z0-9_])/, 'number.hex'],
    [/&B[01]+(?![a-zA-Z0-9_])/, 'number.binary'],
    [/&[HB][a-zA-Z0-9_]*/, 'invalid'],
    [/\d+\.\d+/, 'number'],
    [/\d+/, 'number'],
  ];
  const operators = [
    [/=>|<>|<=|>=|<<|>>|:=|=|<|>/, 'operator'],
    [/\+|-|\*|\/|\\|\^|&/, 'operator'],
  ];
  const identifier = /[a-zA-Z_][a-zA-Z0-9_]*/;
  const rem = /REM(?=\s|$)[^\r\n]*/;
  const invalid = /[#%$@]/;
  const prefix = pattern => new RegExp('^(?:' + pattern.source + ')', 'i');
  const matchers = rules => rules.map(([pattern, type]) => [prefix(pattern), type]);
  const numbers = matchers(numeric), ops = matchers(operators);
  function matchFirst(rules, text) {
    for (const [pattern, type] of rules) {
      const match = pattern.exec(text);
      if (match) return {text:match[0], type};
    }
    return null;
  }

  // Both adapters use the same ordered transitions. At an incomplete line the
  // editor recovers to root; this is a display policy, not a parser diagnostic.
  const newline = [/\r\n|\r|\n/, 'white', 'reset'];
  const commentRules = [[/'[^\r\n]*/, 'comment'], [rem, 'comment']];
  const stringStart = [
    [/(\$)(")/, 'interpolatedOpen', 'push:interpolatedString'],
    [/"/, 'string.quote', 'push:string'],
  ];
  const stringRules = [
    newline,
    [/""/, 'string.escape'],
    [/"/, 'string.quote', 'pop'],
    [/[^"\r\n]+/, 'string'],
  ];
  const states = {
    root: [newline, ...commentRules, [/@"/, 'string.quote', 'push:multilineString'], ...stringStart],
    string: stringRules,
    multilineString: [[/\r\n|\r|\n/, 'string'], ...stringRules.slice(1)],
    interpolatedString: [
      newline,
      [/\{\{|\}\}/, 'string.escape'],
      [/""/, 'string.escape'],
      [/\{/, 'delimiter.interpolation', 'push:interpolation'],
      [/"/, 'string.quote', 'pop'],
      [/[^"{}\r\n]+/, 'string'],
      [/\}/, 'string'],
    ],
    interpolation: [
      newline, ...commentRules, [/@"/, 'string.quote', 'push:string'], ...stringStart,
      [/\}/, 'delimiter.interpolation', 'pop'],
      [/:(?!=)/, 'formatColon', 'switch:interpolationFormat'],
    ],
    interpolationFormat: [
      newline,
      [/\}/, 'delimiter.interpolation', 'pop'],
      [/"/, 'string.quote', 'rematchPop'],
      [/[^}"\r\n]+/, 'string'],
    ],
  };
  const compiledStates = Object.fromEntries(Object.entries(states).map(([name, rules]) =>
    [name, rules.map(([pattern, type, transition])=>[new RegExp(pattern.source, 'iy'), type, transition, pattern === rem])]));
  function walkStrings(source, emit, readCode) {
    const stack = ['root'];
    let position = 0;
    while (position < source.length) {
      const state = stack[stack.length - 1];
      let matched = false;
      for (const [pattern, type, transition, isRem] of compiledStates[state]) {
        // REM must start an identifier token, even in the character-wise mask.
        if (isRem && position > 0 && /[A-Za-z0-9_]/.test(source[position-1])) continue;
        pattern.lastIndex = position;
        const match = pattern.exec(source);
        if (!match) continue;
        matched = true;
        if (transition === 'rematchPop') { stack.pop(); break; }
        const end = position + match[0].length;
        if (type === 'interpolatedOpen') {
          emit(position, position+1, 'delimiter.interpolation');
          emit(position+1, end, 'string.quote');
        } else emit(position, end, type, state, transition);
        position = end;
        if (transition === 'reset') stack.length = 1;
        else if (transition === 'pop') stack.pop();
        else if (transition?.startsWith('push:')) stack.push(transition.slice(5));
        else if (transition?.startsWith('switch:')) stack[stack.length-1] = transition.slice(7);
        break;
      }
      if (!matched) {
        const length = readCode(source, position, state);
        if (!Number.isInteger(length) || length < 1 || position+length > source.length)
          throw new Error('Invalid code token length');
        position += length;
      }
    }
  }

  function monarchStringStates(codeTokens) {
    const result = {};
    for (const [name,rules] of Object.entries(states)) {
      result[name] = rules.map(([pattern,kind,transition])=>{
        if (kind === 'interpolatedOpen') return [pattern, ['delimiter.interpolation',
          {token:'string.quote', bracket:'@open', next:'@interpolatedString'}]];
        if (transition === 'rematchPop') return [pattern,{token:'@rematch',next:'@pop'}];
        const token = kind === 'formatColon' ? 'delimiter' : kind;
        if (!transition) return [pattern,token];
        const action = {token};
        if (transition === 'reset') action.next = '@popall';
        else if (transition === 'pop') action.next = '@pop';
        else if (transition.startsWith('push:')) action.next = '@'+transition.slice(5);
        else if (transition.startsWith('switch:')) action.switchTo = '@'+transition.slice(7);
        if (kind === 'string.quote' || kind === 'delimiter.interpolation')
          action.bracket = transition === 'pop' ? '@close' : '@open';
        return [pattern,action];
      });
      if (name === 'root' || name === 'interpolation') result[name].push(...codeTokens, [/[ \t]+/,'white']);
    }
    return result;
  }

  function isDataInstruction(source, position, word) {
    if (!/^(DATA|READ|RESTORE)$/i.test(word)) return false;
    const before = source.slice(Math.max(source.lastIndexOf('\n', position - 1), source.lastIndexOf('\r', position - 1)) + 1, position);
    return /^(?:[ \t]*|[ \t]*IF\b[^\r\n]*\b(?:THEN|ELSE)[ \t]*)$/i.test(before) && !/^[ \t]*[=(.\[]/.test(source.slice(position + word.length));
  }

  const api = {
    isDataInstruction,
    numeric, operators, identifier, rem, invalid, prefix, walkStrings, monarchStringStates,
    matchNumber:text=>matchFirst(numbers,text),
    matchOperator:text=>matchFirst(ops,text),
  };
  if (typeof module === 'object' && module.exports) module.exports = api;
  root.AxiomLexicalRules = api;
})(typeof window === 'undefined' ? globalThis : window);
// Axiom IDE — лёгкий разбор строк Axiom: маска кода и форма объявлений.
// Единственная реализация грамматики объявлений для lang-features.js (структура
// документа, дополнение, подписи, наведение) и semantic-colors.js (предварительная
// раскраска). Подключается раньше обоих; сборка руководства встраивает этот файл
// в начало своей копии semantic-colors.js.
(function (root, factory) {
  const lexical = root.AxiomLexicalRules || (typeof module === 'object' && module.exports ? require('./lexical-rules.js') : undefined);
  const api = factory(lexical);
  if (typeof module === 'object' && module.exports) module.exports = api;
  root.AxiomSourceScan = api;
})(typeof window === 'undefined' ? globalThis : window, function (lexical) {
  'use strict';
  if (!lexical) throw new Error('lexical-rules.js must be loaded before source-scan.js');


  // Strips trailing comments ('... and REM ...) and line continuations are not a thing in
  // Axiom, so a purely line-based scan is enough for the outline and completion locals.
  function codeOf(line) {
    const { commentStart } = lexicalCode(line);
    return line.slice(0, commentStart);
  }

  // Preserve offsets while hiding literal text, comments and interpolation formats.
  function lexicalCode(line) {
    // No quotes or comment introducers: the code is already its own mask.
    if (!/["']|REM(?=\s|$)/i.test(line)) return {mask:line,commentStart:line.length};
    const mask = line.split('');
    const nextSpecial = /["'$@\r\n}:]|REM(?=\s|$)/ig;
    let commentStart = line.length;
    lexical.walkStrings(line, (start,end,type)=>{
      if (type === 'comment') commentStart = Math.min(commentStart,start);
      if (type === 'comment' || type === 'formatColon' || type.startsWith('string'))
        mask.fill(' ',start,end);
    }, (source,position) => {
      // Only a state-changing character can alter the mask; skip code runs.
      nextSpecial.lastIndex = position+1;
      const next = nextSpecial.exec(source);
      return (next ? next.index : source.length)-position;
    });
    return { mask: mask.join(''), commentStart };
  }

  // Protect physical-line consumers from declarations and comments inside a
  // multiline string. Preserve offsets and EOLs, and keep ordinary code intact.
  function maskMultiline(source) {
    if (!source.includes('@"')) return source;
    const parts = source.split('');
    lexical.walkStrings(source, (start, end, type, state, transition) => {
      if (state !== 'multilineString' && transition !== 'push:multilineString') return;
      for (let i = start; i < end; i++) {
        if (parts[i] !== '\r' && parts[i] !== '\n') parts[i] = ' ';
      }
    }, () => 1);
    return parts.join('');
  }

  function closingDelimiter(text, start) {
    const stack = [], pairs = {')': '(', ']': '['};
    const code = lexicalCode(text).mask;
    for (let i = start; i < code.length; i++) {
      const ch = code[i];
      if (ch === '(' || ch === '[') stack.push(ch);
      else if (ch === ')' || ch === ']') {
        if (stack.pop() !== pairs[ch]) return -1;
        if (!stack.length) return i;
      }
    }
    return -1;
  }

  function splitTopLevel(text, separator = ',') {
    const parts = [], code = lexicalCode(text).mask;
    let depth = 0, start = 0;
    for (let i = 0; i < code.length; i++) {
      if ('([{'.includes(code[i])) depth++;
      else if (')]}'.includes(code[i])) depth--;
      else if (code[i] === separator && depth === 0) { parts.push(text.slice(start, i)); start = i + 1; }
    }
    parts.push(text.slice(start));
    return parts;
  }

  // Суффикс массива в тексте типа: INTEGER[,] → {elementType, rank, square}.
  // Массивный результат функции сам массивом не является.
  function arraySuffix(type) {
    if (typeof type !== 'string' || /^FUNCTION\b/i.test(type)) return null;
    const match = type.trim().match(/^(.*?)\s*(?:\[([\s,]*)\]|\(([\s,]*)\))$/);
    if (!match) return null;
    return {elementType: match[1].trim(), rank: ((match[2] ?? match[3]).match(/,/g) || []).length + 1, square: match[2] !== undefined};
  }

  // Элемент и ранг массива; пустой элемент (тип из одной пары скобок) не является типом.
  function arrayType(type) {
    const suffix = arraySuffix(type);
    return suffix && suffix.elementType ? {elementType: suffix.elementType, rank: suffix.rank} : null;
  }

  // Начало объявления: необязательный BYREF/BYVAL, имя и текст после имени.
  function head(text) {
    const match = text.trim().match(/^(?:(?:BYREF|BYVAL)\s+)?([A-Za-z_]\w*)\b/i);
    return match ? {name: match[1], rest: text.trim().slice(match[0].length).trim()} : null;
  }

  // Скобка массива сразу после имени, даже незакрытая: раскраске важна форма
  // объявления, а ранг незакрытого массива неизвестен.
  function nameBracket(text) {
    const ch = head(text)?.rest[0];
    return ch === '[' || ch === '(' ? ch : null;
  }

  // Эти средства читают только форму объявления, не выводят тип начального выражения.
  function declaration(text) {
    const start = head(text);
    if (!start) return null;
    const label = text.trim();
    let rest = start.rest, arrayRank = 0, suffix = '';
    if (rest[0] === '[' || rest[0] === '(') {
      const end = closingDelimiter(rest, 0);
      if (end < 0) return {name: start.name, type: null, arrayRank: 0, label};
      arrayRank = splitTopLevel(rest.slice(1, end)).length;
      suffix = rest[0] + ','.repeat(arrayRank - 1) + rest[end];
      rest = rest.slice(end + 1).trim();
    }
    const typeText = /^AS\s+/i.test(rest) ? splitTopLevel(rest.replace(/^AS\s+/i, ''), '=')[0].trim() : null;
    const type = typeText ? typeText.replace(/\s*\[([\s,]*)\]\s*$/, (_, rank) => '[' + rank.replace(/\s/g, '') + ']')
      .replace(/\s*\(([\s,]*)\)\s*$/, (_, rank) => '(' + rank.replace(/\s/g, '') + ')') + suffix : null;
    const typeSuffix = arraySuffix(type);
    const typeRank = typeSuffix ? typeSuffix.rank : 0;
    return {name: start.name, type, arrayRank: arrayRank || typeRank,
      squareArray: suffix.startsWith('[') || (!suffix && typeSuffix?.square === true),
      arraySuffix: suffix,
      label, initializer: splitTopLevel(rest, '=')[1]?.trim() || null};
  }

  // DIM и параметры используют общую часть AS после группы имён.
  // DIM допускает ещё общий инициализатор; параметр — нет. Не переносим
  // тип через завершённую группу и не выдумываем его для незакрытых скобок.
  function declarationGroups(text, variables) {
    const items = [], pending = [];
    for (const segment of splitTopLevel(String(text || ''))) {
      const label = segment.trim();
      if (!label) continue;
      const item = declaration(label);
      if (!item) {
        pending.length = 0;
        if (!variables) items.push({name: label, type: '', label});
        continue;
      }
      items.push(item);
      if (item.arraySuffix === undefined) { pending.length = 0; continue; }
      const hasInitializer = splitTopLevel(label, '=').length > 1;
      if (!item.type && !hasInitializer) { pending.push(item); continue; }
      const sharedType = item.type && (item.arraySuffix
        ? item.type.slice(0, -item.arraySuffix.length) : item.type);
      for (const earlier of pending.splice(0)) {
        if (sharedType) {
          earlier.type = sharedType + earlier.arraySuffix;
          const suffix = arraySuffix(earlier.type);
          earlier.arrayRank = earlier.arrayRank || suffix?.rank || 0;
          earlier.squareArray = earlier.squareArray || (!earlier.arraySuffix && suffix?.square === true);
        }
        if (hasInitializer) earlier.initializer = item.initializer;
      }
    }
    return items;
  }

  function parseParams(text) { return declarationGroups(text, false); }
  function parseVariables(text) { return declarationGroups(text, true); }

  // Тип кортежа сохраняет порядок и общий AS у группы имён.
  function tupleFields(type) {
    if (typeof type !== 'string') return null;
    type = type.trim();
    if (type[0] !== '(' || closingDelimiter(type, 0) !== type.length - 1) return null;
    const parts = splitTopLevel(type.slice(1, -1)).map(p => p.trim());
    if (parts.length < 2 || parts.some(p => !p)) return null;
    const named = parts.some(p => /^[A-Za-z_]\w*\s+AS\s+/i.test(p));
    const fields = [], pending = [];
    for (const part of parts) {
      const match = /^([A-Za-z_]\w*)\s+AS\s+(.+)$/i.exec(part);
      if (named && match) {
        pending.push(match[1]);
        for (const name of pending.splice(0)) fields.push({name, type: match[2].trim()});
      } else if (named && /^[A-Za-z_]\w*$/.test(part)) pending.push(part);
      else if (!named) fields.push({name: 'Item' + (fields.length + 1), type: part});
      else return null;
    }
    if (pending.length || fields.length < 2) return null;
    if (named) for (const [index, field] of [...fields].entries())
      fields.push({name: 'Item' + (index + 1), type: field.type});
    return fields;
  }

  // Строка без внешних пробелов и одного начального PUBLIC/PRIVATE.
  function withoutModifier(line) {
    return line.trim().replace(/^(?:PUBLIC|PRIVATE)\s+/i, '');
  }

  // Строка объявления: подпрограмма, TYPE или DIM/CONST после необязательного
  // PUBLIC/PRIVATE. Какую строку передать, решает потребитель: без комментария
  // (codeOf) или с замаскированными строками и комментариями.
  function declarationLine(line) {
    const code = withoutModifier(line);
    let m;
    if ((m = code.match(/^(SUB|FUNCTION)\s+([A-Za-z_]\w*)\s*\(/i))) {
      const open = m[0].length - 1, close = closingDelimiter(code, open);
      return {routine: {kind: m[1].toUpperCase(), name: m[2],
        paramText: close < 0 ? null : code.slice(open + 1, close).trim(),
        result: close < 0 ? null : code.slice(close + 1).trim().match(/^AS\s+(.+)$/i)?.[1] || null}};
    }
    if ((m = code.match(/^TYPE\s+([A-Za-z_]\w*)/i))) return {type: m[1]};
    if ((m = code.match(/^(DIM|CONST)\s+(.+)$/i))) return {variable: {kind: m[1].toUpperCase(), text: m[2]}};
    return null;
  }


  // Общие лексические границы подпрограмм и блоков. Это терпимый
  // предварительный анализ, а не проверка допустимости исходника.
  function routineScopes(lines) {
    const root = {kind: 'ROOT', name: '', lineNo: 0, parent: null};
    const at = [];
    let frame = root;
    const enter = (kind, name, lineNo, implicit = null) => {
      frame = {kind, name, lineNo, endLineNo: null, parent: frame, implicit};
    };
    const close = (kind, lineNo) => {
      if (frame.kind !== kind) return false;
      frame.endLineNo = lineNo;
      frame = frame.parent;
      return true;
    };
    for (const [index, raw] of lines.entries()) {
      const lineNo = index + 1, code = withoutModifier(raw);
      const start = /^(SUB|FUNCTION|TYPE)\s+([A-Za-z_]\w*)/i.exec(code);
      const end = /^END\s+(SUB|FUNCTION|TYPE|IF|WHILE|TRY|SELECT)\b/i.exec(code);
      if (start) enter(start[1].toUpperCase(), start[2], lineNo);
      else if (/^IF\b.*\bTHEN\s*$/i.test(code)) enter('IF', '', lineNo);
      else if (/^(ELSEIF\b.*\bTHEN\s*$|ELSE\s*$)/i.test(code)) {
        if (close('IF', lineNo - 1)) enter('IF', '', lineNo);
      } else if (/^WHILE\b/i.test(code)) enter('WHILE', '', lineNo);
      else if (/^DO(?:\s+(?:WHILE|UNTIL)\b.*)?\s*$/i.test(code)) enter('DO', '', lineNo);
      else if (/^FOR\b/i.test(code)) {
        const name = /^FOR\s+(?:EACH\s+(?:BYREF\s+|BYVAL\s+)?)?([A-Za-z_]\w*)(?:\s+IN\b|\s*=)/i.exec(code)?.[1];
        enter('FOR', '', lineNo, name ? {name, type:null} : null);
      } else if (/^TRY\s*$/i.test(code)) enter('TRY', '', lineNo);
      else if (/^(CATCH\b|FINALLY\s*$)/i.test(code)) {
        if (close('TRY', lineNo - 1)) {
          const name = /^CATCH\s+([A-Za-z_]\w*)/i.exec(code)?.[1];
          enter('TRY', '', lineNo, name ? {name,type:"ERROR",readonly:true} : null);
        }
      } else if (/^SELECT\s+CASE\b/i.test(code)) enter('SELECT', '', lineNo);
      else if (/^CASE\b/i.test(code)) {
        close('CASE', lineNo - 1);
        if (frame.kind === 'SELECT') enter('CASE', '', lineNo);
      }
      at.push(frame);
      if (end) {
        const kind = end[1].toUpperCase();
        if (kind === 'SELECT') close('CASE', lineNo);
        close(kind, lineNo);
      } else if (/^NEXT\b/i.test(code)) close('FOR', lineNo);
      else if (/^LOOP\b/i.test(code)) close('DO', lineNo);
    }
    return {root, at};
  }

  // Binder связывает глобальные операторы до тел подпрограмм. Вложенное
  // тело видит переменные родителя, объявленные до входа в это тело; имена
  // соседней подпрограммы не входят в цепочку. TYPE не является замыканием.
  function scopeChain(frame, lineNo) {
    const chain = [];
    let before = lineNo, inRoutine = false;
    for (let current = frame; current; current = current.parent) {
      if (current.kind === 'TYPE') continue;
      if (current.kind === 'SUB' || current.kind === 'FUNCTION') inRoutine = true;
      chain.push({frame: current, before: current.kind === 'ROOT' && inRoutine ? Infinity : before});
      before = current.lineNo;
    }
    return chain;
  }
  return { routineScopes, scopeChain, codeOf, lexicalCode, maskMultiline, closingDelimiter, splitTopLevel, arrayType, declaration, nameBracket, withoutModifier, parseParams, parseVariables, tupleFields, declarationLine };
});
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
