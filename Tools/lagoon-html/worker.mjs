import variant from '@jitl/quickjs-wasmfile-release-sync';
import bytes from '@jitl/quickjs-wasmfile-release-sync/wasm';
import { newQuickJSWASMModuleFromVariant, newVariant } from 'quickjs-emscripten-core';
import { bootstrap } from './bootstrap.mjs';
import { readHtml } from './html.mjs';
import { attributes, drawArity, elements, limits, matchesSelector, selectors, storage } from './policy.mjs';

const initialized = newQuickJSWASMModuleFromVariant(newVariant(variant, { wasmBinary: bytes.buffer }));
void initialized.catch(() => {});
let vm;
let step;
let runtime;
let deadline;
let interrupted = false;
let busy = false;
let tokens = 60;
let lastStep = performance.now();

self.addEventListener('message', async ({ data }) => {
  if (busy) return;
  busy = true;
  try {
    const started = performance.now();
    let presentation;
    if (data.type === 'open' && !vm && typeof data.html === 'string') {
      if (new TextEncoder().encode(data.html).length > limits.html || !storage(data.save)) throw Error('format');
      const quickjs = await initialized;
      const { children, scripts, styles, images } = readHtml(data.html);
      runtime = quickjs.newRuntime({ memoryLimitBytes: 16 * 1024 * 1024, maxStackSizeBytes: 256 * 1024 });
      runtime.setInterruptHandler(() => {
        interrupted ||= performance.now() >= deadline;
        return interrupted;
      });
      vm = runtime.newContext();
      deadline = performance.now() + 180;
      const parameters = [children, data.save, limits, [...elements], [...attributes], drawArity];
      step = result(vm.evalCode('(' + bootstrap.toString() + ')(...' + JSON.stringify(parameters) +
        ',(' + selectors.toString() + '),(' + matchesSelector.toString() + '))',
        'lagoon-guest-adapter.js', { type: 'global' }));
      for (const script of scripts) {
        result(vm.evalCode(script, 'lagoon-guest.js', { type: 'global' })).dispose();
        runJobs();
      }
      presentation = { styles, images };
    } else if (data.type === 'step' && step) {
      tokens = Math.min(60, tokens + (started - lastStep) * 0.18);
      lastStep = started;
      if (tokens < 1) { interrupted = true; throw Error('budget'); }
      deadline = started + Math.min(tokens, 22);
    } else {
      throw Error('operation');
    }

    const delta = vm.newNumber(data.delta || 0);
    const input = vm.newString(JSON.stringify(data.input || []));
    let output;
    try {
      output = result(vm.callFunction(step, vm.undefined, delta, input));
      const jobs = runJobs();
      if (performance.now() >= deadline) {
        interrupted = true;
        throw Error('timeout');
      }
      if (vm.typeof(output) !== 'string') throw Error('result');
      const message = vm.getString(output);
      if (message.length > 256 * 1024) throw Error('result');
      if (data.type === 'step') tokens -= performance.now() - started;
      self.postMessage({ type: 'frame', presentation, queuedJobs: jobs > 0 || runtime.hasPendingJob(), message });
    } finally {
      delta.dispose();
      input.dispose();
      output?.dispose();
    }
  } catch {
    // Guest exception objects can have getters and custom coercion. Drop the handle untouched.
    self.postMessage({ type: 'error', reason: interrupted ? 'time' : vm ? 'script' : 'load' });
    self.close();
  } finally {
    busy = false;
  }
});

function result(value) {
  if (value.error) {
    value.error.dispose();
    throw Error('execution');
  }
  return value.value;
}

function runJobs() {
  const jobs = runtime.executePendingJobs(64);
  if (jobs.error) {
    jobs.error.dispose();
    throw Error('job');
  }
  return jobs.value;
}





