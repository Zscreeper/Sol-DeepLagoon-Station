// Jukebox files are local Ogg Vorbis resources. Seek at page boundaries and
// decode a short window, not several minutes of PCM per source or seek.
(() => {
  'use strict';
  function packets(page, visit) {
    const data = page.bytes;
    let start = 27 + data[26], end = start;
    for (let i = 27; i < 27 + data[26]; i++) {
      end += data[i];
      if (data[i] === 255) continue;
      visit(data.subarray(start, end));
      start = end;
    }
  }

  function index(buffer) {
    const data = new Uint8Array(buffer);
    const view = new DataView(buffer);
    const pages = [];
    // Station's catalogue has two header pages and complete packets per
    // audio page. Reject other layouts without disrupting speech or video.
    for (let at = 0; at < data.length;) {
      if (view.getUint32(at) !== 0x4f676753 || data[at + 4] || data[at + 5] & 1 ||
          view.getUint32(at + 10, true) || pages.length >= 8192) throw Error('Ogg page');
      const end = at + 27 + data[at + 26];
      let next = end;
      for (let i = at + 27; i < end; i++) next += data[i];
      if (!(next <= data.length) || data[end - 1] === 255) throw Error('Ogg size');
      pages.push({ bytes: data.subarray(at, next), end: view.getUint32(at + 6, true) });
      at = next;
    }

    const headers = [];
    for (const page of pages.splice(0, 2)) packets(page, p => headers.push(p));
    if (headers.length !== 3 || !pages.length || headers[0][0] !== 1 || headers[1][0] !== 3 ||
        headers[2][0] !== 5 || headers[0][11] !== 1) throw Error('Vorbis headers');
    const rate = new DataView(buffer, headers[0].byteOffset).getUint32(12, true);
    if (rate < 8000 || rate > 48000) throw Error('Vorbis rate');
    // WebCodecs expects the three Vorbis headers with Xiph lacing.
    const sizes = [2];
    for (let i = 0; i < 2; i++) {
      let n = headers[i].length;
      while (n >= 255) { sizes.push(255); n -= 255; }
      sizes.push(n);
    }
    const description = new Uint8Array(headers.reduce((n, p) => n + p.length, sizes.length));
    description.set(sizes);
    let at = sizes.length;
    for (const p of headers) { description.set(p, at); at += p.length; }
    return { pages, rate, config: { codec: 'vorbis', numberOfChannels: 1, sampleRate: rate, description } };
  }

  async function decode(track, from) {
    const { pages, rate, config } = track;
    const target = Math.floor(from * rate);
    const first = pages.findIndex(page => page.end > target);
    if (first < 0) return null;
    // Vorbis overlaps adjacent packets. Include a page of pre-roll, then
    // align the decoded samples to the final granule, not the seek request.
    const begin = Math.max(0, first - 1);
    let last = first;
    while (last + 1 < pages.length && pages[last].end < target + 4 * rate) last++;
    const end = pages[last].end;
    const length = end - (pages[begin - 1]?.end || 0);
    if (length <= 0 || length > rate * 16) throw Error('Vorbis window');
    const pcm = new Float32Array(length + 8192);
    let offset = 0, invalid = false;
    const decoder = new AudioDecoder({
      output(block) {
        try {
          if (block.numberOfChannels !== 1 || block.sampleRate !== rate || offset + block.numberOfFrames > pcm.length) {
            invalid = true;
            return;
          }
          block.copyTo(pcm.subarray(offset), { planeIndex: 0, format: 'f32-planar' });
          offset += block.numberOfFrames;
        } finally { block.close(); }
      },
      error() { invalid = true; },
    });
    try {
      decoder.configure(config);
      const submit = data => decoder.decode(new EncodedAudioChunk({ type: 'key', timestamp: 0, data }));
      for (let i = begin; i <= last; i++) packets(pages[i], submit);
      await decoder.flush();
      if (invalid || !offset) throw Error('Vorbis decode');
      return { start: begin ? end - offset : 0, end, samples: pcm.subarray(0, offset) };
    } finally {
      if (decoder.state !== 'closed') decoder.close();
    }
  }

  window.createCameraMusic = (getBytes, outputRate) => {
    const pending = [];
    let track, playing, disposed = false;

    function prepare(item, from) {
      if (disposed || item !== track || !item.pages || item.loading || item.failed) return;
      const at = from * item.rate;
      if (at >= item.pages.at(-1).end) return;
      const current = item.windows.find(w => at >= w.start && at < w.end);
      if (current && (at + item.rate < current.end || current.end === item.pages.at(-1).end ||
          item.windows.some(w => w.end > current.end && w.start <= current.end))) return;
      item.loading = true;
      decode(item, current ? current.end / item.rate : from).then(w => {
        if (w && !disposed && track === item) {
          item.windows.push(w);
          if (item.windows.length > 2) item.windows.shift();
        }
      }).catch(() => { item.failed = true; }).finally(() => { item.loading = false; });
    }

    function change(ev) {
      if (disposed || typeof AudioDecoder === 'undefined' || !Number.isInteger(ev.id) ||
          !Number.isFinite(ev.position) || !Number.isFinite(ev.ms) || !Number.isFinite(ev.gain)) return;
      if (ev.id && track?.id !== ev.id) {
        const item = track = { id: ev.id, windows: [] };
        getBytes('sound.ogg?id=' + ev.id).then(buffer => {
          if (disposed || track !== item) return;
          Object.assign(item, index(buffer));
          prepare(item, ev.position);
        }).catch(() => { item.failed = true; });
      }
      if (ev.id) prepare(track, ev.position);
      const start = Math.round(ev.ms * outputRate / 1000);
      if (pending.at(-1)?.start === start) pending.pop();
      if (pending.length >= 64) pending.shift();
      pending.push({ start, source: ev.id ? track : null, position: ev.position, gain: ev.gain });
    }

    function mix(samples, start) {
      if (disposed) return;
      let pos = start;
      const end = start + samples.length;
      while (pos < end) {
        while (pending.length && pending[0].start <= pos) playing = pending.shift();
        const stop = Math.min(end, pending[0]?.start ?? end);
        const item = playing?.source;
        if (item?.pages && !item.failed) {
          const time = playing.position + (pos - playing.start) / outputRate;
          prepare(item, time);
          let frame = time * item.rate;
          const step = item.rate / outputRate;
          let w = item.windows.find(part => frame >= part.start && frame < part.end);
          for (let i = pos; i < stop; i++, frame += step) {
            if (!w || frame >= w.end) w = item.windows.find(part => frame >= part.start && frame < part.end);
            if (!w) break;
            const x = frame - w.start, j = Math.floor(x);
            const a = w.samples[j] ?? 0;
            const b = w.samples[j + 1] ?? a;
            samples[i - start] += (a + (b - a) * (x - j)) * playing.gain;
          }
        }
        pos = stop;
      }
    }

    return { change, mix, close() { disposed = true; pending.length = 0; playing = track = null; } };
  };
})();
