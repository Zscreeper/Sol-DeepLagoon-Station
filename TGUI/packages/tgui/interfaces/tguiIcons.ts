// Lazy icons for TGUI windows whose host sends sprites on request (research console, lathes). Not an
// interface: only .js, .jsx and .tsx files of this folder are routed.
//
// A window asks for an icon by key the first time it is shown (`act('icons', {ids})`); the host answers
// with `data.iconBatch`, which is merged here and delivered to the components that show that key.

import { globalStore } from 'common/redux';
import { useCallback, useEffect, useSyncExternalStore } from 'react';

import { selectBackend, sendAct } from '../backend';

export type IconLayer = { url: string; color: string };

type IconBatch = { icons: { id: string; layers: IconLayer[] }[] };

const MAX_IDS_PER_REQUEST = 100;

// common/redux is untyped JavaScript; this is the part of the store used here.
type Store = {
  getState: () => unknown;
  subscribe: (listener: () => void) => () => void;
};
const getStore = () => globalStore as unknown as Store;

const NO_LAYERS: IconLayer[] = [];
const layersById = new Map<string, IconLayer[]>();
const listenersById = new Map<string, Set<() => void>>();
const requested = new Set<string>();
const attempts = new Map<string, number>();

let pending: string[] = [];
let flushScheduled = false;
let attached = false;
let lastBatch: IconBatch | undefined;

// The host replaces `iconBatch` on every delivery, so batches are merged here,
// synchronously on each store change, before React can coalesce them.
const onStoreChange = () => {
  const { data } = selectBackend<{ iconBatch?: IconBatch }>(getStore().getState());
  if (data.iconBatch === lastBatch) {
    return;
  }
  lastBatch = data.iconBatch;
  for (const icon of data.iconBatch?.icons ?? []) {
    // Empty replies are retryable, and must never erase a previously rendered item.
    if (!icon.layers?.length || icon.layers.some(layer => !layer.url)) continue;
    layersById.set(icon.id, icon.layers);
    requested.delete(icon.id);
    attempts.delete(icon.id);
    listenersById.get(icon.id)?.forEach((listener) => listener());
  }
};

const attach = () => {
  if (!attached) {
    attached = true;
    getStore().subscribe(onStoreChange);
  }
};

const flush = () => {
  flushScheduled = false;
  while (pending.length > 0) {
    const ids = pending.slice(0, MAX_IDS_PER_REQUEST);
    pending = pending.slice(MAX_IDS_PER_REQUEST);
    sendAct('icons', { ids: ids.join(',') });
    setTimeout(() => {
      for (const id of ids) {
        if (layersById.has(id)) continue;
        requested.delete(id);
        if (listenersById.get(id)?.size) requestIcon(id);
      }
    }, 5000);
  }
};

const requestIcon = (id: string) => {
  if (!id) return;
  attach();
  if (requested.has(id) || layersById.has(id) || (attempts.get(id) ?? 0) >= 3) {
    return;
  }
  requested.add(id);
  attempts.set(id, (attempts.get(id) ?? 0) + 1);
  pending.push(id);
  if (!flushScheduled) {
    flushScheduled = true;
    setTimeout(flush, 0);
  }
};

/** Returns the icon layers for a key and asks the host for them the first time they are shown. */
export const useIcon = (id: string, inline?: IconLayer[]): IconLayer[] => {
  const valid = inline?.length && inline.every(layer => layer.url) ? inline : undefined;
  const subscribe = useCallback(
    (listener: () => void) => {
      attach();
      let listeners = listenersById.get(id);
      if (!listeners) {
        listeners = new Set();
        listenersById.set(id, listeners);
      }
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
        if (!listeners.size) {
          listenersById.delete(id);
          attempts.delete(id);
        }
      };
    },
    [id],
  );
  useEffect(() => {
    if (!valid) {
      requestIcon(id);
      return;
    }
    // A later partial snapshot can arrive after a tab switch or document reuse.
    layersById.set(id, valid);
    requested.delete(id);
    attempts.delete(id);
  }, [id, valid]);
  const cached = useSyncExternalStore(
    subscribe,
    () => layersById.get(id) ?? NO_LAYERS,
  );
  return valid ?? cached;
};
