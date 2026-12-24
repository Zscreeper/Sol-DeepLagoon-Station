const assert = require('node:assert/strict');
const test = require('node:test');
global.window = {};
require('../../Resources/Camera/dlchat-admin.js');

class Element {
  constructor(parent, tag, text) {
    this.parent = parent;
    this.tag = tag;
    this.textContent = text;
    this.children = [];
    this.events = Object.create(null);
  }

  addEventListener(event, callback) { this.events[event] = callback; }
  setAttribute() {}
  replaceChildren() { this.children = []; }
  close() { this.events.close?.(); }
  focus() {}
  showModal() {}

  remove() {
    this.parent.children = this.parent.children.filter(child => child !== this);
  }

  find(predicate) {
    return predicate(this) ? this : this.children.map(child => child.find(predicate)).find(Boolean);
  }
}

function fixture(category, id) {
  const root = new Element(null, 'root');
  const content = new Element(null, 'content');
  const writes = [], images = [], routes = [];
  let loads = 0;
  const node = (parent, tag, _, text) => {
    const element = new Element(parent, tag, text);
    parent.children.push(element);
    return element;
  };
  const button = (parent, text, action, callback) =>
    Object.assign(node(parent, 'button', '', text), { action, callback });
  const admin = window.lagoonDLChatAdmin.create({ view: 'moderate', category, id }, 'en', {
    root, node, button, request: (...args) => writes.push(args), refresh: () => {},
    navigate: route => routes.push(route), media: { add: (_, fields) => images.push(fields) },
  });
  const render = (rows, before = 0) => admin.render(content, {}, rows, before, () => loads++);
  const control = action => content.find(element => element.action === action);
  const dialog = () => root.find(element => element.tag === 'dialog');
  const submit = () => dialog().find(element => element.tag === 'form').events.submit({ preventDefault() {} });
  const reason = text => { dialog().find(element => element.tag === 'textarea').value = text; };
  return { admin, control, content, dialog, images, reason, render, routes, submit, writes, loads: () => loads };
}

test('DLChat case list only opens evidence through the case and keeps moderation on the case ID', () => {
  const f = fixture('reports');
  f.render([{ id: 8, item_id: 23, kind: 'message', available: true, resolved: false, text: 'Report reason',
    post_text: 'Should never appear in list', photo_mask: 1 }]);
  assert.deepEqual(f.admin.request(), ['dc_reports', {}]);
  assert.equal(f.content.find(element => element.textContent === 'Should never appear in list'), undefined);
  assert.deepEqual(f.images, []);
  f.control('dc-open-evidence').callback();
  assert.deepEqual(f.routes, [{ view: 'moderate', category: 'evidence', id: 8 }]);
  f.control('dc_hide_case').callback();
  f.reason(' ');
  f.submit();
  assert.deepEqual(f.writes, []);
  f.reason('Case decision');
  f.submit();
  assert.deepEqual(f.writes[0].slice(0, 2), ['dc_hide_case', { id: 8, text: 'Case decision' }]);
  assert.equal(f.control('dc_close_case'), undefined);
});

test('DLChat evidence images are only requested explicitly, with both case and snapshot ID', () => {
  const f = fixture('evidence', 8);
  f.render([{ id: 42, case_id: 8, item_id: 23, role: 'target', text: 'Captured body', photo_mask: 1 << 2 }], 42);
  assert.deepEqual(f.admin.request(), ['dc_evidence', { id: 8 }]);
  assert.deepEqual(f.images, []);
  f.control('dc_photo').callback();
  assert.deepEqual(f.images, [{ site: 15, target: 'evidence', id: 8, slot: 2, reply_id: 42 }]);
  f.control('more').callback();
  assert.equal(f.loads(), 1);
  assert.equal(f.control('dc_hide_case'), undefined);
});
