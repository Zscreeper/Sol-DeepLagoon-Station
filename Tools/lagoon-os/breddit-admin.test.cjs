const assert = require('node:assert/strict');
const test = require('node:test');
global.window = {};
require('../../Resources/Camera/breddit-admin.js');

class Element {
  constructor(parent, tag, text) {
    this.parent = parent;
    this.tag = tag;
    this.textContent = text;
    this.children = [];
    this.events = Object.create(null);
    this.attributes = Object.create(null);
  }

  addEventListener(event, callback) { this.events[event] = callback; }
  setAttribute(name, value) { this.attributes[name] = value; }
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

function fixture(category) {
  const root = new Element(null, 'root');
  const content = new Element(null, 'content');
  const writes = [], images = [], routes = [];
  let refreshes = 0;
  let loads = 0;
  const node = (parent, tag, _, text) => {
    const element = new Element(parent, tag, text);
    parent.children.push(element);
    return element;
  };
  const button = (parent, text, action, callback) =>
    Object.assign(node(parent, 'button', '', text), { action, callback });
  const create = route => window.lagoonBredditAdmin.create({ view: 'moderate', category, ...route }, 'en', {
    root, node, button, request: (...args) => writes.push(args), refresh: () => refreshes++,
    navigate: destination => routes.push(destination), media: { add: (_, fields) => images.push(fields) },
  });
  const admin = create({});
  const render = (rows, before = 0) => admin.render(content, {}, rows, before, () => loads++);
  const control = action => content.find(element => element.action === action);
  const dialog = () => root.find(element => element.tag === 'dialog');
  const submit = () => dialog().find(element => element.tag === 'form').events.submit({ preventDefault() {} });
  const reason = text => { dialog().find(element => element.tag === 'textarea').value = text; };
  return { admin, create, control, dialog, images, reason, render, routes, submit, writes,
    refreshes: () => refreshes, loads: () => loads };
}

test('Breddit reports keep separate reply, thread, report and photo identities', () => {
  const f = fixture('reports');
  f.render([{ id: 8, post_id: 23, thread_id: 14, board: 'b', photo_mask: 10, actor_uid: 'author',
    reporter_uid: 'reader', text: 'Reason provided by reader', resolved: false }], 8);
  assert.deepEqual(f.admin.request(), ['br_reports', {}]);
  assert.deepEqual(f.images.map(photo => [photo.site, photo.id, photo.slot]), [[14, 23, 1], [14, 23, 3]]);
  f.control('more').callback();
  assert.equal(f.loads(), 1);
  f.control('br_hide').callback();
  f.reason(' ');
  f.submit();
  assert.equal(f.writes.length, 0);
  f.reason('Reason');
  f.submit();
  assert.deepEqual(f.writes[0].slice(0, 2), ['br_hide', { id: 23, text: 'Reason' }]);
  f.writes[0][2]();
  assert.equal(f.refreshes(), 1);
  f.control('br_resolve').callback();
  f.reason('Resolved');
  f.submit();
  assert.deepEqual(f.writes[1].slice(0, 2), ['br_resolve', { id: 8, text: 'Resolved' }]);
  f.control('thread-posts').callback();
  assert.deepEqual(f.routes, [{ view: 'moderate', category: 'posts', id: 14 }]);
  assert.deepEqual(f.create(f.routes[0]).request(), ['br_posts', { id: 14 }]);
});

test('Breddit boards and threads expose scoped actions', () => {
  const boards = fixture('boards');
  boards.render([{ id: 1, board: 'b', title: 'Board', threads: 2, hidden: true }]);
  boards.control('br_board_enable').callback();
  boards.reason('Restore board');
  boards.submit();
  assert.deepEqual(boards.writes[0].slice(0, 2), ['br_board_enable', { board: 'b', text: 'Restore board' }]);

  const threads = fixture('threads');
  threads.render([{ id: 14, thread_id: 14, board: 'b', deleted: true, hidden: false }]);
  assert.ok(threads.control('br_hide'));
  assert.equal(threads.control('br_pin'), undefined);
  threads.control('br_hide').callback();
  threads.reason('Hide remaining replies');
  threads.submit();
  assert.deepEqual(threads.writes[0].slice(0, 2), ['br_hide', { id: 14, text: 'Hide remaining replies' }]);
});

test('Breddit moderator can apply scoped bilingual board appearance', () => {
  const mod = fixture('boards');
  mod.render([{ id: 4, board: 'tech', title: 'Technology', theme: 'ocean', accent: 'lagoon',
    banner: 'Ремонт ретрансляторов', banner_en: 'Relay maintenance' }]);
  mod.control('br_board_style').callback();
  mod.reason('');
  mod.submit();
  assert.equal(mod.writes.length, 0);
  mod.reason('Approve thematic appearance');
  mod.submit();
  assert.deepEqual(mod.writes[0].slice(0, 2), ['br_board_style', { board: 'tech', text: 'Approve thematic appearance',
    target: 'ocean', kind: 'lagoon', title: 'Ремонт ретрансляторов', bio: 'Relay maintenance' }]);
});
