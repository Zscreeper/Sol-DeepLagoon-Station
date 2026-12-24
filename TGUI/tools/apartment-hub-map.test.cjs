const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const yaml = require('js-yaml');
const root = path.resolve(__dirname, '../../Resources/Maps');
const tags = ['mapping', 'sequence', 'scalar'].map(kind => new yaml.Type('!type:', { kind, multi: true, construct: (value, tag) => ({ value, tag }) }));
const schema = yaml.DEFAULT_SCHEMA.extend(tags);
const load = file => yaml.load(fs.readFileSync(path.join(root, file + '.yml'), 'utf8'), { schema });
const entities = map => map.entities.flatMap(g => g.entities.map(e => ({ ...e, proto: g.proto })));
const component = (e, type) => e.components.find(c => c.type === type);
const hub = load('_DeepLagoon/Apartments/apartment_hub');
const hubGrid = entities(hub).find(e => e.uid === hub.grids[0]);
for (const type of ['MapGrid', 'DecalGrid', 'Fixtures', 'Gravity', 'ForceAnchor', 'PreventGridAnchorChanges'])
  assert(component(hubGrid, type), `${type} must be present in the editable hub`);
assert(component(hubGrid, 'ApartmentHub'));
assert(component(hubGrid, 'ApartmentProtectedGrid'));
assert.equal(component(hubGrid, 'GridEnvironment').safeAtmosphere, true);
assert.notEqual(component(hubGrid, 'GridEnvironment').alwaysPowered, true, 'Hub uses its mapped power network');
const all = entities(hub);
assert.equal(new Set(all.map(e => e.uid)).size, all.length);
assert.equal(hub.meta.entityCount, all.length);
assert.equal(all.filter(e => e.proto === 'DLApartmentHubMarker').length, 1);
const groups = ['central', 'industrial', 'frontier'];
const panels = all.filter(e => e.proto === 'DLApartmentElevatorPanel');
assert.equal(panels.length, 3);
assert.deepEqual(panels.map(e => component(e, 'ApartmentHubElevator').group).sort(), groups.toSorted());
const panelPrototype = yaml.load(fs.readFileSync(path.join(root, '../Prototypes/_DeepLagoon/Apartments/apartments.yml'), 'utf8'), { schema })
  .find(p => p.id === 'DLApartmentElevatorPanel');
assert(panelPrototype.components.some(c => c.type === 'WallMount'), 'Elevator panels inherit WallMount');
const gates = all.filter(e => e.proto === 'DLApartmentHubGate');
const gatePrototype = yaml.load(fs.readFileSync(path.join(root, '../Prototypes/_DeepLagoon/Apartments/hub.yml'), 'utf8'), { schema })
  .find(p => p.id === 'DLApartmentHubGate');
assert.equal(gates.length, 7);
const routes = ['central', 'tsf', 'mmc', 'camelot', 'zvezda', 'pdv', 'underground'];
assert.deepEqual(gates.map(e => component(e, 'ApartmentHubGate').route).sort(), routes.toSorted());
assert.deepEqual(gates.map(e => component(e, 'ApartmentHubGate').group ?? 'central').sort(), ['central', 'central', 'frontier', 'frontier', 'industrial', 'industrial', 'industrial']);
const doorRoutes = [
  ['-2.5,-27.5', 'central'], ['3.5,-27.5', 'tsf'], ['-36.5,-30.5', 'mmc'],
  ['-39.5,-27.5', 'camelot'], ['-33.5,-27.5', 'zvezda'],
  ['34.5,-27.5', 'pdv'], ['40.5,-27.5', 'underground'],
];
for (const [pos, route] of doorRoutes) {
  const doors = all.filter(e => /^Airlock/.test(e.proto) && component(e, 'Transform').pos === pos);
  assert.equal(doors.length, 1, route);
  const reader = component(doors[0], 'AccessReader');
  assert(reader, route);
  assert.equal(reader.containerAccessProvider, null, route);
  assert.deepEqual(reader.access, [[`DLApartmentHub_${route}`]], route);
  assert.notEqual(reader.enabled, false, route);
}
const { prepareHub } = require('../../Scripts/prepare-apartment-hub.cjs');
const hubText = fs.readFileSync(path.join(root, '_DeepLagoon/Apartments/apartment_hub.yml'), 'utf8');
assert.equal(prepareHub(hubText), hubText, 'Preparation must preserve the current map byte for byte');
const broken = hubText.replace(/access:\r?\n\s+- - DLApartmentHub_central/, 'access: []');
assert.notEqual(broken, hubText);
assert.equal(prepareHub(broken), hubText, 'Preparation must restore central access without changing other entities');
assert.equal(all.filter(e => e.proto === 'Gateway').length, 0, 'Legacy gateways must not overlap their routed replacements');
for (const file of ['_Mono/Outpost/caelestinus_central', '_Mono/POI/tsfmchalcyon', '_Mono/POI/tsfmchalcyon_hw',
  '_Mono/Supercapitals/chengdu', '_Mono/POI/hokkaido', '_Mono/POI/camelot', '_Mono/POI/Dungeons/zvezda',
  '_Mono/POI/pdvhelios', '_Mono/POI/pdvhelios_hw', '_Mono/Supercapitals/jupiter', '_Mono/Supercapitals/jupiter_hw', '_Mono/POI/underground']) {
  const endpoints = entities(load(file)).filter(e => e.proto === 'DLApartmentHubGate');
  assert.equal(endpoints.length, 1, file);
  const gate = component(endpoints[0], 'ApartmentHubGate');
  assert.equal(gate.station, true, file);
  assert(groups.includes(gate.group ?? 'central'), file);
  assert(routes.includes(gate.route), file);
  assert(!gate.companies.includes('None'), file);
  assert(gate.companies.length || gate.jobs.length, file);
  assert.equal(component(endpoints[0], 'Transform').anchored ?? gatePrototype.components.find(c => c.type === 'Transform').anchored, true, file);
}
console.log('Apartment hub: in-place preparation, three lifts, seven routed gates and doors, twelve station endpoints validated.');
