import { elements, guestAttribute, limits } from './policy.mjs';
import { parse } from 'parse5';

export function readHtml(html) {
  const page = parse(html, { scriptingEnabled: false });
  const scripts = [];
  const styles = [];
  const images = [];
  let nodes = 0;
  let characters = 0;
  function text(value) {
    characters += value.length;
    if (characters > limits.text) throw Error('text');
    return value;
  }

  function visit(node, output, depth) {
    const name = node.nodeName;
    if (depth > limits.depth || ++nodes > limits.nodes) throw Error('nodes');
    if (name === '#text') {
      output.push(['#text', text(node.value)]);
      return;
    }
    if (name === 'script') {
      const type = node.attrs.find(attribute => attribute.name === 'type')?.value;
      if (!node.attrs.some(attribute => attribute.name === 'src') &&
          (!type || type === 'text/javascript' || type === 'application/javascript')) {
        if (scripts.length >= 16) throw Error('scripts');
        scripts.push(node.childNodes.map(child => child.value || '').join(''));
      }
      return;
    }
    if (name === 'style') {
      if (styles.length >= 8) throw Error('styles');
      styles.push(text(node.childNodes.map(child => child.value || '').join('')));
      return;
    }
    if (name === 'html' || name === 'head' || name === 'body' || name === '#document') {
      for (const child of node.childNodes) visit(child, output, depth);
      return;
    }
    if (node.namespaceURI !== 'http://www.w3.org/1999/xhtml' || !elements.has(name)) return;
    const pairs = [];
    let asset = -1;
    for (const { name: key, value } of node.attrs) {
      if (guestAttribute(key) && value.length <= 4096) {
        if (pairs.length >= limits.attributes) throw Error('attributes');
        pairs.push([key, text(value)]);
      }
      if (name === 'img' && key === 'src' && /^data:image\/(?:png|jpeg);base64,/.test(value) &&
          images.length < limits.images) {
        asset = images.length;
        images.push(value);
      }
    }
    const children = [];
    for (const child of node.childNodes) visit(child, children, depth + 1);
    output.push([name, pairs, children, asset]);
  }

  const children = [];
  visit(page, children, 0);
  return { children, scripts, styles, images };
}
