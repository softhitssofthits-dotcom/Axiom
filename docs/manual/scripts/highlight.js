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
(function () {
  const lexical = window.AxiomLexicalRules;
  const identifier = lexical.prefix(lexical.identifier), invalid = lexical.prefix(lexical.invalid);
  const dictionary = window.AxiomCodeDictionary || { keywords: [], types: [], builtins: [] };
  const keywords = new Set(dictionary.keywords.map(word => word.toUpperCase()));
  const types = new Set(dictionary.types.map(word => word.toUpperCase()));
  const builtins = new Set(dictionary.builtins.map(word => word.toUpperCase()));
  function tokenize(source) {
    const tokens = [];
    function emit(start,end,type) {
      if (end > start) tokens.push({start,end,type: type === 'string.quote' ? 'string' : type === 'formatColon' ? 'delimiter' : type, text:source.slice(start,end)});
    }
    lexical.walkStrings(source,emit,(source,position)=>{
      const rest = source.slice(position), char = source[position];
      const placeholder = rest.match(/^<[A-Za-zА-Яа-яЁё_][A-Za-zА-Яа-яЁё0-9_, ()-]*>/);
      if (placeholder) { emit(position,position+placeholder[0].length,'placeholder'); return placeholder[0].length; }
      const number = lexical.matchNumber(rest);
      if (number) { emit(position,position+number.text.length,number.type); return number.text.length; }
      const word = identifier.exec(rest);
      if (word) {
        const name = word[0].toUpperCase();
        const call = /^\s*\(/.test(rest.slice(word[0].length));
        const type = lexical.isDataInstruction(source, position, name) ? 'keyword' : builtins.has(name) && call ? 'support.function' : types.has(name) ? 'type' : keywords.has(name) ? 'keyword' : builtins.has(name) ? 'support.function' : ['PI','ROW','COLUMN'].includes(name) ? 'variable.readonly' : 'identifier';
        emit(position,position+word[0].length,type); return word[0].length;
      }
      const operator = lexical.matchOperator(rest);
      if (operator) { emit(position,position+operator.text.length,operator.type); return operator.text.length; }
      if (invalid.test(rest)) { emit(position,position+1,'invalid'); return 1; }
      if ('⟦⟧'.includes(char)) { emit(position,position+1,'placeholder'); return 1; }
      if ('(),;:.{}[]'.includes(char)) { emit(position,position+1,'delimiter'); return 1; }
      const whitespace = rest.match(/^[^\S\r\n]+/);
      if (whitespace) { emit(position,position+whitespace[0].length,'white'); return whitespace[0].length; }
      emit(position,position+1,'plain'); return 1;
    });
    return tokens;
  }
  function semanticCategories(source, tokens) {
    const lines = source.split(/\r\n|\r|\n/);
    const starts = [0];
    for (const match of source.matchAll(/\r\n|\r|\n/g)) starts.push(match.index + match[0].length);
    const tokenLines = lines.map(() => []);
    let line = 0;
    for (const token of tokens) {
      while (line + 1 < starts.length && starts[line + 1] <= token.start) line++;
      let row = line;
      while (row < starts.length && starts[row] < token.end) {
        tokenLines[row].push({ offset: Math.max(0, token.start - starts[row]), type: token.type });
        row++;
      }
    }
    const classified = window.AxiomSemanticColors?.classify(source, tokenLines);
    const categories = new Map();
    if (!classified) return categories;
    const names = window.AxiomSemanticColors.legend.tokenTypes;
    let row = 0; let column = 0;
    for (let i = 0; i < classified.data.length; i += 5) {
      const delta = classified.data[i]; row += delta;
      column = delta ? classified.data[i + 1] : column + classified.data[i + 1];
      const category = names[classified.data[i + 3]] + (classified.data[i + 4] ? '.readonly' : '');
      categories.set(starts[row] + column, category);
    }
    return categories;
  }
  function highlight(element) {
    const source = element.textContent;
    const tokens = tokenize(source);
    const semantic = semanticCategories(source, tokens);
    const fragment = document.createDocumentFragment();
    for (const token of tokens) {
      if (token.type === 'white' || token.type === 'plain') { fragment.append(document.createTextNode(token.text)); continue; }
      const span = document.createElement('span');
      const category = token.type === 'identifier' ? semantic.get(token.start) || 'identifier' : token.type;
      span.className = 'axiom-token--' + category.replaceAll('.', '-');
      span.textContent = token.text;
      fragment.append(span);
    }
    element.replaceChildren(fragment);
  }
  window.AxiomManualHighlight = { tokenize };
  if (typeof document !== 'undefined') document.querySelectorAll('pre code.language-axiom').forEach(highlight);
})();
