const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const yaml = require('js-yaml');
const tags = ['mapping', 'sequence', 'scalar'].map(kind => new yaml.Type('!type:', { kind, multi: true, construct: value => value }));
const schema = yaml.DEFAULT_SCHEMA.extend(tags);
const hub = yaml.load(fs.readFileSync(path.resolve(__dirname, '../../Resources/Maps/_DeepLagoon/Apartments/apartment_hub.yml'), 'utf8'), { schema });
const all = hub.entities.flatMap(group => group.entities.map(entity => ({ proto: group.proto, entity })));
const comp = (entity, type) => entity.components.find(value => value.type === type);
const root = all.find(entry => entry.entity.uid === hub.grids[0]).entity;
const cell = entity => (comp(entity, 'Transform').pos ?? '0,0').split(',').map(Number).map(Math.floor).join(',');
function floorCells() {
  const cells = new Set();
  for (const [key, chunk] of Object.entries(comp(root, 'MapGrid').chunks)) {
    const [cx, cy] = key.split(',').map(Number), bytes = Buffer.from(chunk.tiles, 'base64');
    assert.equal(chunk.version, 7);
    assert.equal(bytes.length, 16 * 16 * 7);
    for (let y = 0; y < 16; y++) for (let x = 0; x < 16; x++) {
      const tile = hub.tilemap[bytes.readInt32LE((y * 16 + x) * 7)];
      assert(tile, 'Every serialized tile must be defined');
      if (tile !== 'Space') cells.add(`${cx * 16 + x},${cy * 16 + y}`);
    }
  }
  return cells;
}

test('mapped HV and LV networks connect the generator and all three LAPCs on floor', () => {
  const floors = floorCells();
  const generators = all.filter(entry => entry.proto === 'DebugGenerator');
  const apcs = all.filter(entry => entry.proto === 'LargeAPC');
  assert.equal(generators.length, 1);
  assert.equal(apcs.length, 3);
  for (const [pattern, endpoints] of [[/^CableHV$/, [...generators, ...apcs]], [/^CableApcExtension(?:Uncuttable)?$/, apcs]]) {
    const wires = new Set(all.filter(entry => pattern.test(entry.proto)).map(entry => cell(entry.entity)));
    assert(wires.size > 0);
    const reached = new Set(), queue = [wires.values().next().value];
    for (let index = 0; index < queue.length; index++) {
      const key = queue[index]; if (reached.has(key)) continue; reached.add(key);
      assert(floors.has(key), `Cable outside floor: ${key}`);
      const [x, y] = key.split(',').map(Number);
      for (const next of [`${x + 1},${y}`, `${x - 1},${y}`, `${x},${y + 1}`, `${x},${y - 1}`])
        if (wires.has(next) && !reached.has(next)) queue.push(next);
    }
    assert.equal(reached.size, wires.size, `Disconnected ${pattern} network`);
    for (const entry of endpoints) {
      assert.equal(comp(entry.entity, 'Transform').anchored, true);
      assert(wires.has(cell(entry.entity)), `${entry.proto} must connect to ${pattern}`);
    }
  }
});

test('hub keeps safe air, gravity and protection with dedicated always-powered lights', () => {
  assert.equal(comp(root, 'Gravity').enabled, true);
  assert.equal(comp(root, 'Gravity').inherent, true);
  assert.equal(comp(root, 'GridEnvironment').safeAtmosphere, true);
  assert.notEqual(comp(root, 'GridEnvironment').alwaysPowered, true);
  assert.equal(comp(root, 'PacifiedZoneGenerator').wholeGrid, true);
  assert(comp(root, 'ApartmentProtectedGrid'));
  const lights = all.filter(entry => ['AlwaysPoweredWallLight', 'AlwaysPoweredLightLED'].includes(entry.proto));
  assert(lights.length >= 90);
  assert(lights.every(entry => comp(entry.entity, 'Transform').anchored));
  // Serialized atmosphere is an editor snapshot; immutable safe air is applied on
  // load and checked by ApartmentStopAtmosphereTests, rather than a fixed gas mask.
});
