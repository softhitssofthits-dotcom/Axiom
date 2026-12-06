// Внутренний модуль Electron IDE; состояние принадлежит экземпляру AxiomIDE.
(function (window) {
  'use strict';
  const FALLBACK_DICTS = {
    keywords: ['AND','APPEND','AS','BEGINFRAME','BYREF','BYVAL','CAMERA','CANVAS','CASE','CATCH','CIRCLE','CLOSE','CLS','COLOR','CONST','CONTINUE','DIM','DO','DRAW','DRAWCIRCLE','DRAWIMAGE','DRAWLINE','DRAWRECT','DRAWSPRITE','DRAWTILE','DRAWTILELAYER','DRAWTILEMAP','DRAWTEXT','EACH','ELSE','ELSEIF','END','ERROR','EQV','ERASE','EXIT','FALSE','TRUE','FILLCIRCLE','FILLRECT','FINALLY','FOR','FUNCTION','GET','IF','IMP','IMPORT','IN','INPUT','IS','KEY','LINE','LOCATE','LOOP','MOD','MOUSE','NEXT','NOT','OFF','ON','OPEN','OR','OUTPUT','PAINT','PALETTE','PCOPY','PRESERVE','PRESENT','PRESET','PRINT','PRIVATE','PUBLIC','PSET','PUT','REDIM','RESETCAMERA','RETURN','SCREEN','SELECT','SELF','SETMAPTILE','SMOOTH','SLEEP','STEP','STOP','SUB','THEN','TO','TRANSPARENT','TRY','TYPE','UNTIL','USING','VIEW','VIEWPORT','WHILE','WINDOW','XOR'],
    typeNames: ['BOOLEAN','DATE','DATETIME','DECIMAL','DICTIONARY','DOUBLE','FILE','HASHSET','IMAGE','INTEGER','LONG','SPRITE','STRING','TILEMAP','TILESET','TIME','UTCDATETIME'],
    builtins: ['ABS','ASC','CHR','DATE','DATEADD','DATEDIFF','DAY','EOF','EXP','FILEEXISTS','FLOOR','INSTR','INT','JOIN','LCASE','LEFT','LEN','LOG','LTRIM','MID','MIN','MAX','MONTH','NOW','POW','READFILE','REPLACE','RGB','RIGHT','RND','ROUND','SGN','SIN','SQR','STR','SUBSTRCOUNT','TAN','TIME','TIMER','TRIM','TYPE','UCASE','VAL','WEEKDAY','WRITEFILE','YEAR'],
  };

  function dictList(value, fallback) {
    return Array.isArray(value) && value.length > 0 && value.every((x) => typeof x === 'string') ? value.slice() : fallback;
  }

  function setupLanguage() {
    const monaco = this.monaco;
    monaco.languages.register({ id: 'axiom' });

    const meta = this.langMeta;
    const keywords = dictList(meta && meta.keywords, FALLBACK_DICTS.keywords);
    const typeKeywords = dictList(meta && meta.typeNames, FALLBACK_DICTS.typeNames);
    const builtins = dictList(
      meta && Array.isArray(meta.builtins) ? meta.builtins.map((b) => (b && typeof b.name === 'string' ? b.name : null)).filter(Boolean) : null,
      FALLBACK_DICTS.builtins
    );

    const codeTokens = [
      [/&H[0-9a-fA-F]+(?![a-zA-Z0-9_])/, 'number.hex'],
      [/&B[01]+(?![a-zA-Z0-9_])/, 'number.binary'],
      [/&[HB][a-zA-Z0-9_]*/, 'invalid'],
      [/\d+\.\d+/, 'number'],
      [/\d+/, 'number'],
      [/<>|<=|>=|<<|>>|=|<|>/, 'operator'],
      [/\+|-|\*|\/|\\|\^|&/, 'operator'],
      [/[()[\]]/, '@brackets'],
      // После точки стоит имя члена: совпадение с именем самостоятельной
      // встроенной функции не меняет его категорию (например, Contains).
      [/(\.)(\s*)([a-zA-Z_][a-zA-Z0-9_]*)/, ['delimiter', 'white', 'identifier']],
      [/[,;:.]/, 'delimiter'],
      [/[#%$]/, 'invalid'],
      [/[^\x00-\x7F\s]+/, 'invalid'],
      [/[a-zA-Z_][a-zA-Z0-9_]*/, {
        cases: {
          '@keywords': 'keyword',
          '@typeKeywords': 'type',
          '@builtins': 'support.function',
          '@default': 'identifier',
        },
      }],
    ];

    // BASIC: case-insensitive; ' and REM comments; "..." with "" escapes; $"..." with
    // {expression} holes; &H and &B integer literals; decimal numbers.
    const languageDefinition = {
      ignoreCase: true,
      defaultToken: '',
      keywords,
      typeKeywords,
      builtins,
      tokenizer: {
        root: [
          [/(rem\b).*/, 'comment'],
          [/'.*$/, 'comment'],
          [/(\$)(")/, ['delimiter.interpolation', { token: 'string.quote', bracket: '@open', next: '@interpolatedString' }]],
          // Литерал без закрывающей кавычки на этой же строке: подсветка не переносит
          // его на следующую строку, как и компилятор (MB0002).
          [/"(?:""|[^"])*$/, 'string'],
          [/"/, { token: 'string.quote', bracket: '@open', next: '@string' }],
          ...codeTokens,
        ],
        string: [
          [/""/, 'string.escape'],
          [/"/, { token: 'string.quote', bracket: '@close', next: '@pop' }],
          // Monaco разбирает каждую строку отдельно: остаток строки без закрывающей
          // кавычки завершает состояние, как это делает компилятор на конце строки.
          [/[^"]+$/, { token: 'string', next: '@pop' }],
          [/[^"]+/, 'string'],
        ],
        // $"...{expression}...": the hole is highlighted as code, the markers as delimiters.
        // Удвоенные скобки и кавычки — текст, как и в компиляторе.
        interpolatedString: [
          [/\{\{/, 'string.escape'],
          [/\}\}/, 'string.escape'],
          [/\{/, { token: 'delimiter.interpolation', bracket: '@open', next: '@interpolation' }],
          [/""/, 'string.escape'],
          [/"/, { token: 'string.quote', bracket: '@close', next: '@pop' }],
          [/[^"{}]+$/, { token: 'string', next: '@pop' }],
          [/[^"{}]+/, 'string'],
          [/\}/, 'string'],
        ],
        interpolation: [
          [/(\$)(")/, ['delimiter.interpolation', { token: 'string.quote', bracket: '@open', next: '@interpolatedString' }]],
          [/"/, { token: 'string.quote', bracket: '@open', next: '@nestedString' }],
          [/\{/, { token: '@brackets', bracket: '@open', next: '@push' }],
          [/\}/, { token: 'delimiter.interpolation', bracket: '@close', next: '@pop' }],
          ...codeTokens,
          [/\s+/, 'white'],
        ],
        nestedString: [
          [/""/, 'string.escape'],
          [/"/, { token: 'string.quote', bracket: '@close', next: '@pop' }],
          [/[^"]+$/, { token: 'string', next: '@pop' }],
          [/[^"]+/, 'string'],
        ],
      },
    };
    // Один разбор языка, два контекста оформления: редактор и справочные фрагменты.
    monaco.languages.register({ id: 'axiom-reference' });
    monaco.languages.setMonarchTokensProvider('axiom-reference', { ...languageDefinition, tokenPostfix: '.axiom-reference' });
    monaco.languages.setMonarchTokensProvider('axiom', languageDefinition);

    monaco.languages.registerDocumentSemanticTokensProvider('axiom', {
      getLegend: () => window.AxiomSemanticColors.legend,
      provideDocumentSemanticTokens: async (model, lastResultId, cancellation) => {
        const version = model.getVersionId(), source = model.getValue();
        const symbols = await window.LangFeatures?.getSemanticHovers?.(model);
        if (model.isDisposed() || model.getVersionId() !== version || cancellation?.isCancellationRequested) return null;
        return window.AxiomSemanticColors.classify(source, monaco.editor.tokenize(source, 'axiom'), symbols || []);
      },
      releaseDocumentSemanticTokens() {},
    });

    // Вызовы/группировка и массивы имеют собственные пары для сопоставления и раскраски.
    monaco.languages.setLanguageConfiguration('axiom', {
      comments: { lineComment: "'" },
      brackets: [['(', ')'], ['[', ']']],
      colorizedBracketPairs: [['(', ')'], ['[', ']']],
      folding: { markers: { start: /^\s*'\s*#region\s+\S.*$/i, end: /^\s*'\s*#endregion\s*$/i } },
      indentationRules: {
        increaseIndentPattern: /^\s*(?:(?:If|ElseIf)\b.*\bThen|Else|For\b.*|While\b.*|Do(?:\s+(?:While|Until)\b.*)?|(?:Sub|Function|Type)\b.*|Select\s+Case\b.*|Case\b.*|Try|Catch\b.*|Finally)\s*(?:'.*)?$/i,
        decreaseIndentPattern: /^\s*(?:End\s+(?:If|While|Sub|Function|Type|Select|Try)\b|Next\b|Loop\b|Else(?:If)?\b|Case\b|Catch\b|Finally\b)/i,
      },
      autoClosingPairs: [
        { open: '(', close: ')' },
        { open: '[', close: ']' },
        { open: '"', close: '"' },
      ],
      surroundingPairs: [
        { open: '(', close: ')' },
        { open: '[', close: ']' },
        { open: '"', close: '"' },
      ],
    });

    // Themes are generated from the shared registry (themes.js): one description
    // per theme instead of separate copies in Monaco, xterm and the CSS preview.
    for (const def of window.AxiomThemes.list) {
      monaco.editor.defineTheme('axiom-' + def.id, window.AxiomThemes.monacoTheme(def.id));
    }

    // Completion + signature help + hover — builtins from the language registry
    // (ide.langMeta, loaded from `axiom metadata`), document locals from a light model scan.
    if (window.LangFeatures) LangFeatures.register(monaco, this);
  }
  window.AxiomMonarchGrammar = { setupLanguage, FALLBACK_DICTS };
})(window);
