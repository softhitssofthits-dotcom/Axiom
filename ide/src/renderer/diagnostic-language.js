(function(root, factory) {
  if (typeof module === 'object' && module.exports) module.exports = factory();
  else Object.assign(root, factory());
})(typeof window !== 'undefined' ? window : globalThis, function() {
  const english = {
    MB0001:'Invalid character.', MB0002:'Unterminated string.', MB0003:'Invalid numeric literal.', MB0004:'Numeric literal is out of range.',
    MB1001:'Expected token is missing.', MB1002:'Expected an identifier.', MB1003:'Expected an expression.', MB1004:'Unexpected token.', MB1005:'Duplicate ELSE.', MB1006:'Duplicate CASE ELSE.',
    MB2001:'Name is not declared.', MB2002:'Name is already declared in this scope.', MB2003:'Type mismatch.', MB2004:'Wrong number of arguments.', MB2005:'Unknown callable.',
    MB2006:'A SUB cannot return a value.', MB2007:'A return value is required.', MB2008:'Invalid condition.', MB2009:'Invalid FOR control variable.', MB2010:'Cannot assign to a constant.',
    MB2011:'Invalid array access.', MB2012:'RETURN is not valid in this context.', MB2013:'EXIT FOR is not valid in this context.', MB2014:'EXIT DO is not valid in this context.', MB2015:'Invalid SELECT CASE range.',
    MB2016:'Declaration shadows an existing name.', MB2017:'Variable type is required.', MB2018:'Constant is out of range.', MB2019:'A procedure cannot be used as a value.', MB2020:'Value cannot be called.',
    MB2021:'Unknown type.', MB2022:'Invalid TYPE member.', MB2023:'Unknown field.', MB2024:'Invalid field access.', MB2025:'Operation is not supported for a fixed TYPE array field.',
    MB2026:'Invalid fixed-length string declaration.', MB2027:'Invalid default value for a TYPE field.', MB2028:'Invalid BYREF argument.', MB2029:'BYREF is not supported for this callable value.',
    MB2031:'Named and positional TYPE initializers cannot be mixed.', MB2032:'Wrong number of positional TYPE initializers.', MB2033:'Ambiguous constructor or method call.',
    MB2034:'Invalid ON KEY handler.', MB2035:'Invalid ON MOUSE handler.', MB2036:'Invalid ON MOUSE event.', MB2037:'CONTINUE FOR is not valid in this context.', MB2038:'CONTINUE WHILE is not valid in this context.',
    MB2039:'CONTINUE DO is not valid in this context.', MB2040:'Expression statement has no effect.', MB2044:'Field access requires SELF.', MB2045:'Name conflicts with another declaration category.',
    MB2046:'The operation requires a compatible graphics mode. Text mode cannot be used for graphics.', MB2047:'Variable is declared but its value is never used.', MB2048:'NEXT counter name must match the FOR counter.',
    MB2049:'Imported module was not found.', MB2050:'Module name is declared by several files.', MB2051:'Entry module was not found.',
    MB2052:'Cyclic module import.', MB2053:'Module member is private.', MB2054:'Imported name is ambiguous.', MB2055:'Imported name conflicts with a declaration.', MB2056:'Visibility modifier is not valid in this context.',
    MB2057:'Sort field must name an orderable field of a one-dimensional record array.', MB2058:'Sort direction must be STEP 1 or STEP -1, and only in ARRAYSORT or ARRAYTOSORTED.',
    MB2059:'An empty array literal requires a known element type.', MB2060:'Array literal element is not compatible with the element type.', MB2061:'An array literal creates a one-dimensional array only.',
    MB2062:'FOR EACH source must be an array.', MB2063:'FOR EACH loop variable type is not compatible with the element type.',
    MB2065:'Dictionary key type must be STRING, INTEGER or LONG.', MB2066:'Dictionary value type is not supported.', MB2067:'Invalid dictionary member or call form.',
    MB2068:'Set element type must be STRING, INTEGER or LONG.', MB2069:'Invalid set member or call form.', MB2070:'A value is required; a call that returns nothing must be a separate statement.',
    MB2071:'The IN set constructor cannot be empty: list at least one value or range.', MB2072:'The IN set element type is not compatible with the value.', MB2073:'A bracket set constructor is only allowed to the right of the IN operator.',
    MB2074:'Invalid parameter default: use a supported constant expression of a compatible type.', MB2075:'A required parameter cannot follow an optional parameter.',
    MB3001:'Division by zero.', MB3002:'Array index is out of bounds.', MB3003:'Input cannot be converted to the required type.', MB3004:'FOR STEP cannot be zero.', MB3005:'Invalid runtime state.',
    MB3006:'Function completed without returning a value.', MB3007:'Invalid built-in argument.', MB3008:'Numeric overflow.', MB3009:'Function value is empty.', MB3010:'Required graphics mode is not active.', MB3011:'Call stack overflow.', MB3012:'Argument is outside the numeric domain.',
    MB3013:'Failed to allocate array.', MB3014:'Array view refers to released storage.',
    MB3015:'Dictionary does not contain this key.', MB3016:'Dictionary already contains this key.',
    MB3017:'Set entry count exceeds the supported limit.',
    MB4001:'Bytecode does not support this construct.', MB4002:'Cannot capture the value in bytecode.', MB4003:'Cannot create a bytecode JSON snapshot.',
    MB4004:'Cannot read an imported dependency file.',
  };
  const specific = [
    [/^Нельзя присваивать значение константе '(.+)'\.$/, (_m,n) => "Cannot assign a value to constant '"+n+"'."],
    [/^Оператор-выражение не имеет эффекта: выражение не вызывает процедуру или функцию\. Если это вызов, добавьте скобки, например FLUSH\(f\)\.$/, () => "Expression statement has no effect: it does not call a procedure or function. If a call is intended, add parentheses, for example FLUSH(f)."],
    [/^Имя '(.+)' уже объявлено во внешней области видимости\. В цикле FOR \(счётчик FOR всегда локальный\) нельзя объявить его повторно\.$/, (_m,n) => "Name '"+n+"' is already declared in an outer scope. It cannot be redeclared in FOR (the FOR counter is always local)."],
    [/^Имя '(.+)' уже объявлено во внешней области видимости\. В блоке ([A-Z]+) нельзя объявить его повторно\.$/, (_m,n,block) => "Name '"+n+"' is already declared in an outer scope. It cannot be redeclared in the "+block+" block."],
    [/^Имя '(.+)' уже объявлено во внешней области видимости\. В этом месте нельзя объявить его повторно\.$/, (_m,n) => "Name '"+n+"' is already declared in an outer scope. It cannot be redeclared here."],
    [/^Диапазон CASE \.\.\. TO допустим только для числовых, строковых или временных значений одного вида\.$/, () => "CASE ... TO ranges require numeric, string or temporal values of the same kind."],
    [/^Оператор '(.+)' неприменим к типам (.+) и (.+)\.$/, (_m,op,a,b) => "Operator '"+op+"' is not applicable to types "+a+" and "+b+"."],
    [/^TYPE '(.+)' не может прямо или косвенно содержать поле своего же типа\.$/, (_m,n) => "TYPE '"+n+"' cannot directly or indirectly contain a field of its own type."],
    [/^Поле '(.+)' в TYPE использует недопустимое значение по умолчанию\. Используйте константный литерал без обращения к переменным, вызовам и полям\.$/, (_m,n) => "TYPE field '"+n+"' has an invalid default value. Use a constant literal without variable, call or field references."],
    [/^Поле '(.+)' в TYPE может иметь только скалярный встроенный тип или другой пользовательский TYPE\.$/, (_m,n) => "TYPE field '"+n+"' must have a built-in scalar type or another user-defined TYPE."],
    [/^Тип значения словаря (.+) не поддерживается: допускаются числа, строки, BOOLEAN, временные значения, TYPE и массивы\.$/, (_m,t) => "Dictionary value type "+t+" is not supported: numbers, strings, BOOLEAN, temporal values, TYPE and arrays are allowed."],
    [/^Число значений не совпадает с числом компонентов кортежа\.$/, () => "The number of values does not match the number of tuple components."],
    [/^После NEXT и необязательного имени счётчика ожидается конец строки\.$/, () => "Expected end of line after NEXT and the optional counter name."],
    [/^Управляющая переменная FOR '(.+)' должна иметь тип INTEGER, LONG или DOUBLE, получен (.+)\. Счётчик FOR всегда локальный: используйте числовые границы и не объявляйте переменную с именем счётчика заранее\.$/, (_m,n,t) => "FOR control variable '"+n+"' must have type INTEGER, LONG or DOUBLE, received "+t+". The FOR counter is always local: use numeric bounds and do not declare a variable with the counter name beforehand."],
    [/^Недопустимый (двоичный|шестнадцатеричный) литерал '(.+)': после (&[BH]) требуются цифры соответствующей системы счисления без суффикса\.$/, (_m,kind,n,prefix) => "Invalid "+(kind==="двоичный"?"binary":"hexadecimal")+" literal '"+n+"': "+prefix+" must be followed by digits of the corresponding base without a suffix."],
    [/^Операция '(.+)' недопустима: графический режим ещё не выбран\. Перед этой операцией включите графический режим (.+)\.$/, (_m,n,mode) => "Operation '"+n+"' is not allowed: no graphics mode has been selected. Enable graphics mode "+mode.replace(/ или /g," or ")+" before this operation."],
    [/^Операция '(.+)' недопустима: выбран текстовый режим SCREEN 0\. Перед этой операцией включите графический режим (.+)\.$/, (_m,n,mode) => "Operation '"+n+"' is not allowed: text mode SCREEN 0 is selected. Enable graphics mode "+mode.replace(/ или /g," or ")+" before this operation."],
    [/^В ON KEY нужно указать имя процедуры SUB без параметров или с одним параметром STRING, а не '(.+)'\.$/, (_m,n) => "ON KEY requires a SUB with no parameters or one STRING parameter, not '"+n+"'."],
    [/^Недопустимый символ: '(.+)'\.$/s, (_m,n) => "Invalid character: '"+n+"'."],
    [/^Имя '(.+)' используется и как переменная, и как процедура \(SUB\/FUNCTION\)\. Проверьте, не опечатка ли это\.$/, (_m,n) => "Name '"+n+"' is used as both a variable and a procedure (SUB/FUNCTION). Check for a typo."],
    [/^Диапазон в наборе IN несовместим по типу со значением (.+): допустимы числа, строки и временные значения одного вида\.$/, (_m,t) => "IN set range is incompatible with value type "+t+": numbers, strings and temporal values of the same kind are allowed."],
    [/^Ключевое слово '(.+)' нельзя использовать как имя\.$/, (_m,n) => "Keyword '"+n+"' cannot be used as a name."],
    [/^Недопустимый числовой литерал '(.+)': ведущие нули не допускаются\.$/, (_m,n) => "Invalid numeric literal '"+n+"': leading zeros are not allowed."],
    [/^Целочисленный литерал '(.+)' выходит за диапазон LONG\.$/, (_m,n) => "Integer literal '"+n+"' is outside the LONG range."],
    [/^Неожиданный маркер конца блока: '(.+)'\.$/, (_m,n) => "Unexpected block terminator: '"+n+"'."],
    [/^Функция '(.+)' не поддерживает элементы типа (.+)\.$/, (_m,n,t) => "Function '"+n+"' does not support elements of type "+t+"."],
    [/^Функция или процедура '(.+)' не объявлена\.$/, (_m,n) => "Function or procedure '"+n+"' is not declared."],
    [/^В SUB '(.+)' нельзя возвращать значение\.$/, (_m,n) => "SUB '"+n+"' cannot return a value."],
    [/^В FUNCTION '(.+)' требуется RETURN со значением\.$/, (_m,n) => "FUNCTION '"+n+"' requires RETURN with a value."],
    [/^Условие должно иметь тип BOOLEAN, получен (.+)\.$/, (_m,t) => "Condition must have type BOOLEAN, received "+t+"."],
    [/^Процедуру '(.+)' нельзя использовать как значение\.$/, (_m,n) => "Procedure '"+n+"' cannot be used as a value."],
    [/^Значение типа (.+) нельзя вызывать как функцию\.$/, (_m,t) => "A value of type "+t+" cannot be called as a function."],
    [/^Тип (.+) не содержит поле '([^']+)'\.(?: Возможно, вы имели в виду поле '([^']+)'\.)?$/, (_m,t,n,hint) => "Type "+t+" has no field '"+n+"'."+(hint?" Did you mean '"+hint+"'?":"")],
    [/^Аргумент параметра BYREF должен быть простой переменной того же типа без промежуточного преобразования\.$/, () => "A BYREF argument must be a simple variable of the same type without an intermediate conversion."],
    [/^Позиционная форма TYPE '(.+)' требует (\d+) аргумент\(а\/ов\) по числу полей, получено (\d+)\.$/, (_m,n,want,got) => "Positional TYPE '"+n+"' requires "+want+" arguments to match its fields, received "+got+"."],
    [/^Вызов '(.+)' неоднозначен: подходят несколько перегруженных методов: (.+)\.$/, (_m,n,methods) => "Call '"+n+"' is ambiguous: multiple overloads match: "+methods+"."],
    [/^Поле '(.+)' типа '(.+)' доступно только через SELF: напишите (.+)\.$/, (_m,n,t,form) => "Field '"+n+"' of type '"+t+"' is accessible only through SELF: write "+form+"."],
    [/^Переменная '(.+)' объявлена, но её значение нигде не используется\.$/, (_m,n) => "Variable '"+n+"' is declared but its value is never used."],
    [/^Элемент литерала массива имеет тип (.+), несовместимый с типом элементов (.+)\.$/, (_m,t,e) => "Array literal element has type "+t+", incompatible with element type "+e+"."],
    [/^Тип ключа словаря должен быть STRING, INTEGER или LONG, а указан (.+)\.$/, (_m,t) => "Dictionary key type must be STRING, INTEGER or LONG, but "+t+" was specified."],
    [/^Count — свойство словаря '(.+)' и записывается без скобок: (.+)\.$/, (_m,n,form) => "Count is a property of dictionary '"+n+"' and is written without parentheses: "+form+"."],
    [/^Массив был переразмерен или освобождён во время обхода FOR EACH\.$/, () => "Array was resized or released during FOR EACH."],
    [/^Имя счётчика после NEXT '(.+)' должно совпадать с именем счётчика FOR '(.+)'\.$/, (_m,actual,expected) => "NEXT counter '"+actual+"' must match FOR counter '"+expected+"'."],
    [/^Имя '(.+)' не объявлено\.(.*)$/s, (_m,n,tail) => "Name '"+n+"' is not declared."+(tail.includes('CALL')?' Axiom has no CALL statement; call a procedure as Foo().':'')],
    [/^Имя '(.+)' уже объявлено в этой области видимости\.$/, (_m,n) => "Name '"+n+"' is already declared in this scope."],
    [/^Ожидалось выражение\.$/, () => 'Expected an expression.'],
    [/^Ожидался (.+)\.$/, (_m,n) => 'Expected '+(n.includes('идентификатор')?'an identifier':n.includes('конец')?'end of statement':n)+'.'],
    [/^Неизвестный тип '(.+)'\.$/, (_m,n) => "Unknown type '"+n+"'."],
    [/^Неверное число аргументов у '(.+)': ожидалось (.+), получено (\d+)\.$/, (_m,n,expected,actual) => "Wrong number of arguments for '"+n+"': expected "+expected.replace('не менее','at least').replace('от ','from ').replace(' до ',' to ').replace(' или ',' or ')+', received '+actual+'.'],
    [/^Несовместимые типы: ожидался (.+), получен (.+)\.$/, (_m,expected,actual) => 'Type mismatch: expected '+expected+', received '+actual+'.'],
    [/^Для переменной '(.+)' в DIM нужно указать тип через AS или инициализатор для вывода типа\.$/, (_m,n) => "Variable '"+n+"' in DIM requires an AS type or an initializer for type inference."],
    [/^Константное числовое значение выходит за диапазон (.+)\.$/, (_m,type) => 'Constant numeric value is outside the range of '+type+'.'],
    // Множество: сообщения содержат имена и перечень членов, поэтому
    // переводятся отдельными образцами, а не одной общей строкой кода.
    // Перечень членов приходит по-русски с союзом «и», который заменяется.
    [/^Тип элемента множества должен быть STRING, INTEGER или LONG, а указан (.+)\.$/, (_m,type) => 'Set element type must be STRING, INTEGER or LONG, but '+type+' was specified.'],
    [/^Множество (.+) не содержит член '(.+)'\. Доступны (.+)\.$/, (_m,type,member,available) => "Set "+type+" does not contain member '"+member+"'. Available: "+available.replace(/\s+и\s+/, ', and ')+'.'],
    [/^Count — свойство множества '(.+)' и записывается без скобок: (.+)\.$/, (_m,name,form) => "Count is a property of set '"+name+"' and is written without parentheses: "+form+'.'],
    [/^'(.+)' — метод множества (.+) и вызывается со скобками: (.+)\. Свойство Count записывается без скобок\.$/, (_m,member,type,call) => "'"+member+"' is a method of set "+type+' and is called with parentheses: '+call+'. The Count property is written without parentheses.'],
    [/^Множество '(.+)' не индексируется: элементами управляют (.+), а Count читается без скобок\.$/, (_m,name,members) => "Set '"+name+"' is not indexed: elements are managed by "+members.replace(/\s+и\s+/, ' and ')+', and Count is read without parentheses.'],
    [/^Ожидалось значение\. Вызов, который ничего не возвращает, записывается отдельным оператором, а не внутри PRINT\.$/, () => 'Expected a value. A call that returns nothing is written as a separate statement, not inside PRINT.'],
    [/^Несовместимые типы: ожидался (.+), получен (.+)\. Тип коллекции должен совпадать точно, включая тип элемента\.$/, (_m,expected,actual) => 'Type mismatch: expected '+expected+', received '+actual+'. The collection type must match exactly, including the element type.'],
    [/^Не удалось добавить элемент в множество: число элементов превышает предел (.+)\.$/, (_m,limit) => 'Failed to add a set element: the element count exceeds the limit of '+limit+'.'],
    [/^Не удалось объединить множества: число элементов превышает предел (.+)\.$/, (_m,limit) => 'Failed to union the sets: the element count exceeds the limit of '+limit+'.'],
  ];
  function text(d, locale) {
    if (d.code === 'IDE0001') {
      return `${d.code}: ${locale === 'en'
        ? 'An internal error occurred while preparing or running the program. See the IDE log for technical details.'
        : 'Внутренняя ошибка при подготовке или выполнении программы. Технические подробности находятся в журнале IDE.'}`;
    }
    if (locale !== 'en' || !/^MB\d{4}$/.test(d.code)) return `${d.code}: ${d.message}`;
    if (d.messageEn) return `${d.code}: ${d.messageEn}`;
    if (!/[А-Яа-яЁё]/.test(String(d.message))) return `${d.code}: ${d.message}`;
    for (const [pattern, translate] of specific) {
      const match = String(d.message).match(pattern);
      if (match) { const result = translate(...match); if (!/[А-Яа-яЁё]/.test(result.replace(/'[^']*'/g,''))) return `${d.code}: ${result}`; }
    }
    const description = english[d.code] || 'Language diagnostic.';
    const details = [...String(d.message).matchAll(/'([^']+)'/g)].map(m => m[0]);
    return `${d.code}: ${description}${details.length ? ' Context: '+details.join(',')+'.' : ''}`;
  }
  return { DiagnosticLanguage: { english, text } };
});
