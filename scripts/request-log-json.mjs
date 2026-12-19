// A JSON reader that keeps what JSON.parse throws away: the order of members (integer-like names are reordered by
// JSON.parse) and the text of numbers (0.50 and 0.5 are one number to JSON.parse and two tokens on the wire).

export class Token {
  constructor(text) {
    this.text = text;
  }
}

export class Members {
  constructor(pairs) {
    this.pairs = pairs;
  }

  get(name) {
    return this.pairs.find(([key]) => key === name)?.[1];
  }

  has(name) {
    return this.pairs.some(([key]) => key === name);
  }

  without(...names) {
    return new Members(this.pairs.filter(([key]) => !names.includes(key)));
  }
}

const NUMBER = /-?\d+(\.\d+)?([eE][+-]?\d+)?/y;

export function parseJson(text) {
  let index = 0;

  const fail = (message) => {
    throw new SyntaxError(`${message} at ${index}`);
  };
  const skip = () => {
    while (index < text.length && ' \t\r\n'.includes(text[index])) index += 1;
  };
  const expect = (character) => {
    if (text[index] !== character) fail(`expected ${character}`);
    index += 1;
  };
  const literal = (word, value) => {
    if (!text.startsWith(word, index)) fail('unexpected token');
    index += word.length;
    return value;
  };

  function string() {
    const start = index;
    index += 1;
    while (index < text.length && text[index] !== '"') index += text[index] === '\\' ? 2 : 1;
    if (index >= text.length) fail('unterminated string');
    index += 1;
    return JSON.parse(text.slice(start, index));
  }

  function list() {
    index += 1;
    const items = [];
    skip();
    if (text[index] === ']') {
      index += 1;
      return items;
    }
    for (;;) {
      items.push(value());
      skip();
      if (text[index] !== ',') break;
      index += 1;
    }
    expect(']');
    return items;
  }

  function members() {
    index += 1;
    const pairs = [];
    skip();
    if (text[index] === '}') {
      index += 1;
      return new Members(pairs);
    }
    for (;;) {
      skip();
      if (text[index] !== '"') fail('expected a member name');
      const name = string();
      skip();
      expect(':');
      pairs.push([name, value()]);
      skip();
      if (text[index] !== ',') break;
      index += 1;
    }
    expect('}');
    return new Members(pairs);
  }

  function value() {
    skip();
    const character = text[index];
    if (character === '"') return string();
    if (character === '{') return members();
    if (character === '[') return list();
    if (character === 't') return literal('true', true);
    if (character === 'f') return literal('false', false);
    if (character === 'n') return literal('null', null);
    NUMBER.lastIndex = index;
    const match = NUMBER.exec(text);
    if (match === null) fail('unexpected token');
    index += match[0].length;
    return new Token(match[0]);
  }

  const result = value();
  skip();
  if (index !== text.length) fail('unexpected text after the value');
  return result;
}

export function stringify(node) {
  if (node instanceof Token) return node.text;
  if (node instanceof Members) {
    return `{${node.pairs.map(([name, member]) => `${JSON.stringify(name)}:${stringify(member)}`).join(',')}}`;
  }
  if (Array.isArray(node)) return `[${node.map(stringify).join(',')}]`;
  return JSON.stringify(node);
}
