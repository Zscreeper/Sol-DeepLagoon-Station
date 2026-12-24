(() => {
  'use strict';

  const width = 640;
  const height = 360;
  const fps = 15;
  const sampleRate = 48000;
  const packetSamples = 960;
  const bufferMs = 350;
  const limitMs = 60000;
  const segmentMs = 2000;
  const segmentLimit = 512 * 1024;
  const videoLimit = 8 * 1024 * 1024;
  const jpegLimit = 512 * 1024;
  const maxFrameLoads = 3;
  const maxAudioLoads = 3;
  const maxSoundRequests = 64;
  const maxPcmSamples = 2 * 1024 * 1024;
  const videoConfig = { codec: 'vp8', width, height, bitrate: 650000, framerate: fps };
  const audioConfig = { codec: 'opus', sampleRate, numberOfChannels: 1, bitrate: 48000 };
  const canvas = document.getElementById('viewfinder');
  const context = canvas.getContext('2d', { alpha: false });
  let current = null;

  function getBytes(path, responseType = 'arraybuffer') {
    return new Promise((resolve, reject) => {
      const request = new XMLHttpRequest();
      request.open('GET', path);
      request.responseType = responseType;
      request.timeout = 750;
      request.onload = () => {
        if (request.status === 200) resolve(request.response);
        else reject(new Error('Ресурс камеры недоступен.'));
      };
      request.onerror = request.ontimeout = () => reject(new Error('Не удалось получить данные камеры.'));
      request.send();
    });
  }

  async function decodeImage(session, slot) {
    const bitmap = await getBytes('frame.bmp?t=' + slot + '.' + (session.consumed.shift() || 0), 'blob');
    // XHR now owns the data. Acknowledge it before decoding to free the host
    // buffer, even if the decoder or the recorder is temporarily behind.
    if (session !== current) return null;
    session.consumed.push(slot);
    if (!session.legacyDecoder && typeof createImageBitmap === 'function') {
      try {
        return await createImageBitmap(bitmap);
      } catch {
        // Some embedded decoders only support BMP through an image element.
        session.legacyDecoder = true;
      }
    }
    const image = new Image();
    const url = URL.createObjectURL(bitmap);
    try {
      image.src = url;
      await image.decode();
      return image;
    } finally {
      URL.revokeObjectURL(url);
    }
  }

  function cancel() {
    const session = current;
    if (!session) return;
    current = null;
    clearTimeout(session.firstFrameTimeout);
    clearInterval(session.pulse);
    session.music?.close();
    session.lastImage?.close?.();
    for (const queued of session.frames) queued.image.close?.();
    session.frames.length = 0;
    session.lastImage = null;
    if (session.videoEncoder && session.videoEncoder.state !== 'closed') session.videoEncoder.close();
    if (session.audioEncoder && session.audioEncoder.state !== 'closed') session.audioEncoder.close();
  }

  function fail(session, error, reason = 'encoder') {
    if (current !== session) return;
    cancel();
    window.cameraFailure(error instanceof Error ? error.message : String(error),
      session.video && !session.live ? reason : null);
  }

  async function start(video, live = false) {
    cancel();
    const session = {
      video, live, segmentStart: 0, frames: [], captions: [], notes: [], assets: new Map(), chunks: [], receivedFrame: false,
      newestAnnouncedMs: -1, nextSample: 0, bytes: 0, dueMs: null, newestPhoto: -1,
      frameLoads: 0, consumed: [], audioLoads: 0, soundRequests: 0, pcmSamples: 0, presentedMs: -1,
    };
    current = session;
    context.fillStyle = '#000';
    context.fillRect(0, 0, width, height);
    session.firstFrameTimeout = setTimeout(() => fail(session, 'Камера не получила изображение.', 'no-frame'), 4000);
    if (!video) return;
    if (!window.VideoEncoder || !window.AudioEncoder || !window.VideoFrame || !window.AudioData || !window.OfflineAudioContext) {
      fail(session, 'Этот клиент не поддерживает запись VP8 и Opus.', 'unsupported');
      return;
    }
    session.decoder = new OfflineAudioContext(1, 1, sampleRate);
    session.music = window.createCameraMusic(getBytes, sampleRate);
  }

  function paint(session, ms) {
    session.presentedMs = ms;
    // The game publishes frame times as floats and a rounding fraction must not delay a whole frame.
    while (session.frames.length && (!session.lastImage || session.frames[0].ms <= ms + 0.1)) {
      session.lastImage?.close?.();
      const frame = session.frames.shift();
      session.lastImage = frame.image;
      session.captions = frame.captions;
    }

    // The operator sees a native viewport. Only composite into the hidden
    // web canvas when there is text to draw or the legacy decoder is in use.
    if (!session.legacyDecoder && typeof ImageBitmap !== 'undefined' &&
        session.lastImage instanceof ImageBitmap && !session.captions.some(p => p.until > ms))
      return session.lastImage;
    if (!session.lastImage) return canvas;
    context.drawImage(session.lastImage, 0, 0, width, height);
    context.font = 'bold 15px sans-serif';
    context.textBaseline = 'middle';
    for (const popup of session.captions) {
      if (popup.until <= ms) continue;
      const { x, y, w, h } = popup;
      context.fillStyle = popup.emote ? 'rgba(42, 27, 49, .9)' : 'rgba(17, 26, 34, .9)';
      context.fillRect(x, y, w, h);
      context.fillStyle = '#fff';
      const lines = popup.text.split('\n');
      const lineHeight = (h - 4) / lines.length;
      lines.forEach((text, i) => context.fillText(text, x + 7, y + 2 + (i + .5) * lineHeight, w - 14));
    }
    return canvas;
  }

  function videoFrame(session, ms, timestamp) {
    const source = paint(session, ms);
    try {
      return new VideoFrame(source, { timestamp });
    } catch (error) {
      if (source === canvas) throw error;
      session.legacyDecoder = true;
      context.drawImage(source, 0, 0, width, height);
      return new VideoFrame(canvas, { timestamp });
    }
  }

  async function jpeg(session, image) {
    context.drawImage(image, 0, 0, width, height);
    for (const quality of [0.9, 0.75, 0.55]) {
      const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg', quality));
      if (current !== session) return;
      if (blob?.type === 'image/jpeg' && blob.size > 0 && blob.size <= jpegLimit) {
        cancel();
        window.cameraResult(blob);
        return;
      }
    }
    fail(session, 'Не удалось сохранить снимок JPEG.');
  }

  function writeChunk(session, track, chunk) {
    if (current !== session) return;
    session.bytes += chunk.byteLength;
    if (session.bytes > (session.live ? segmentLimit : videoLimit)) {
      fail(session, 'Размер записи превысил 8 Qb.', 'too-large');
      return;
    }
    const bytes = new Uint8Array(chunk.byteLength);
    chunk.copyTo(bytes);
    session.chunks.push({ track, ms: Math.round(chunk.timestamp / 1000), duration: chunk.duration,
      bytes, key: chunk.type === 'key' });
    if (!session.live && session.bytes > videoLimit * 0.9 && !session.requestedStop) {
      session.requestedStop = true;
      window.cameraStop();
    }
  }

  function join(parts) {
    const bytes = new Uint8Array(parts.reduce((size, part) => size + part.length, 0));
    let offset = 0;
    for (const part of parts) {
      bytes.set(part, offset);
      offset += part.length;
    }
    return bytes;
  }

  function uint(value) {
    const bytes = [value & 255];
    while ((value >>>= 8) !== 0) bytes.unshift(value & 255);
    return Uint8Array.from(bytes);
  }

  function header(id, size) {
    let length = 1;
    while (size >= (2 ** (length * 7) - 1)) length++;
    return join([uint(id), uint(size + 2 ** (length * 7))]);
  }

  function element(id, value) {
    const bytes = typeof value === 'string' ? new TextEncoder().encode(value) :
      typeof value === 'number' ? uint(value) : Array.isArray(value) ? join(value) : value;
    return join([header(id, bytes.length), bytes]);
  }

  function makeWebm(session) {
    const duration = new Uint8Array(8);
    new DataView(duration.buffer).setFloat64(0, session.dueMs);
    const head = element(0x1a45dfa3, [element(0x4286, 1), element(0x42f7, 1), element(0x42f2, 4),
      element(0x42f3, 8), element(0x4282, 'webm'), element(0x4287, 4), element(0x4285, 2)]);
    const info = element(0x1549a966, [element(0x2ad7b1, 1000000), element(0x4489, duration),
      element(0x4d80, 'DeepLagoon Station'), element(0x5741, 'DeepLagoon Station')]);

    const opusHead = session.opusHead;
    if (!opusHead || opusHead.length < 19 || new TextDecoder().decode(opusHead.subarray(0, 8)) !== 'OpusHead')
      throw new Error('Кодировщик Opus не создал заголовок дорожки.');
    const preSkip = new DataView(opusHead.buffer, opusHead.byteOffset).getUint16(10, true);
    const frequency = new Uint8Array(8);
    new DataView(frequency.buffer).setFloat64(0, sampleRate);
    const tracks = element(0x1654ae6b, [
      element(0xae, [element(0xd7, 1), element(0x73c5, 1), element(0x83, 1), element(0x86, 'V_VP8'),
        element(0x23e383, Math.round(1e9 / fps)), element(0xe0, [element(0xb0, width), element(0xba, height)])]),
      element(0xae, [element(0xd7, 2), element(0x73c5, 2), element(0x83, 2), element(0x86, 'A_OPUS'),
        element(0x63a2, opusHead), element(0x56aa, Math.round(preSkip * 1e9 / sampleRate)), element(0x56bb, 80000000),
        element(0xe1, [element(0xb5, frequency), element(0x9f, 1)])]),
    ]);

    const clusters = [];
    let blocks = [];
    let clusterTime = -1;
    session.chunks.sort((a, b) => a.ms - b.ms || a.track - b.track);
    const lastAudio = session.chunks.findLast(chunk => chunk.track === 2);
    const paddingNs = lastAudio ? Math.round((lastAudio.ms + (lastAudio.duration ?? 20000) / 1000 -
      preSkip * 1000 / sampleRate - session.dueMs) * 1e6) : 0;
    for (const chunk of session.chunks) {
      const time = Math.max(0, chunk.ms);
      if (clusterTime < 0 || time - clusterTime >= 1000) {
        if (blocks.length) clusters.push(element(0x1f43b675, blocks));
        clusterTime = time;
        blocks = [element(0xe7, clusterTime)];
      }
      const offset = time - clusterTime;
      const block = Uint8Array.of(0x80 | chunk.track, offset >> 8, offset & 255, chunk.key ? 0x80 : 0);
      if (chunk === lastAudio && paddingNs > 0) {
        block[3] = 0;
        const padding = uint(paddingNs);
        const signedPadding = padding[0] & 0x80 ? join([Uint8Array.of(0), padding]) : padding;
        blocks.push(element(0xa0, [element(0xa1, [block, chunk.bytes]), element(0x75a2, signedPadding)]));
      } else {
        blocks.push(element(0xa3, [block, chunk.bytes]));
      }
    }
    if (blocks.length) clusters.push(element(0x1f43b675, blocks));
    const segmentSize = info.length + tracks.length + clusters.reduce((size, cluster) => size + cluster.length, 0);
    return new Blob([head, header(0x18538067, segmentSize), info, tracks, ...clusters], { type: 'video/webm' });
  }

  async function finishVideo(session) {
    session.finishing = true;
    clearInterval(session.pulse);
    try {
      await Promise.all([session.videoEncoder.flush(), session.audioEncoder.flush()]);
      if (current !== session) return;
      if (!session.chunks.some(chunk => chunk.track === 1)) return fail(session, 'Камера не записала видео.', 'no-frame');
      const blob = makeWebm(session);
      if (blob.size > videoLimit) return fail(session, 'Размер записи превысил 8 Qb.', 'too-large');
      cancel();
      window.cameraResult(blob);
    } catch (error) {
      fail(session, error);
    }
  }

  function openEncoders(session) {
    session.videoEncoder = new VideoEncoder({
      output: chunk => writeChunk(session, 1, chunk), error: error => fail(session, error),
    });
    session.audioEncoder = new AudioEncoder({
      output: (chunk, metadata) => {
        if (metadata?.decoderConfig?.description) session.opusHead = new Uint8Array(metadata.decoderConfig.description);
        writeChunk(session, 2, chunk);
      },
      error: error => fail(session, error),
    });
    session.videoEncoder.configure(videoConfig);
    session.audioEncoder.configure(audioConfig);
  }

  function beginVideo(session) {
    openEncoders(session);
    session.nextFrame = 0;
    session.pulse = setInterval(() => {
      try { pump(session); }
      catch (error) { fail(session, error); }
    }, 8);
    pump(session);
  }

  function mixPacket(session, limit = session.dueMs ?? limitMs, offset = 0) {
    const start = session.nextSample;
    const end = Math.min(start + packetSamples, Math.round(limit * sampleRate / 1000));
    const samples = new Float32Array(end - start);
    session.notes = session.notes.filter(note => note.end > start);

    for (const note of session.notes) {
      const lo = Math.max(start, note.start);
      const hi = Math.min(end, note.end);
      for (let dst = lo; dst < hi; dst++) {
        const index = (dst - note.start) * note.pitch;
        const left = Math.floor(index);
        const fraction = index - left;
        const a = note.samples[left];
        const b = note.samples[left + 1] ?? a;
        samples[dst - start] += (a + (b - a) * fraction) * note.gain;
      }
    }

    session.music.mix(samples, start);
    for (let i = 0; i < samples.length; i++) samples[i] = Math.max(-1, Math.min(1, samples[i]));
    const packet = new AudioData({
      format: 'f32', sampleRate, numberOfFrames: samples.length, numberOfChannels: 1,
      timestamp: Math.round(start * 1e6 / sampleRate - offset * 1000), data: samples,
    });
    session.nextSample = end;
    try { session.audioEncoder.encode(packet); }
    finally { packet.close(); }
  }

  function pump(session) {
    if (current !== session || session.finishing) return;
    if (session.live) {
      pumpLive(session);
      return;
    }
    // Both tracks follow server ticks. Leave time for frame reads and sound
    // decoding, then flush the tail only when the server confirms the stop.
    const playable = session.dueMs ?? (session.newestAnnouncedMs - bufferMs);
    const latestSlot = Math.floor(playable * fps / 1000);
    while (session.videoEncoder.encodeQueueSize < 3 && session.nextFrame <= latestSlot &&
        session.nextFrame * 1000 / fps < (session.dueMs ?? limitMs) - 0.001) {
      const slot = session.nextFrame++;
      const frame = videoFrame(session, slot * (1000 / fps), Math.round(slot * 1e6 / fps));
      try { session.videoEncoder.encode(frame, { keyFrame: slot % fps === 0 }); }
      finally { frame.close(); }
    }
    const finalSample = Math.round((session.dueMs ?? limitMs) * sampleRate / 1000);
    while (session.audioEncoder.encodeQueueSize < 4 && session.nextSample * 1000 / sampleRate <= playable && session.nextSample < finalSample)
      mixPacket(session);

    if (session.dueMs != null && session.nextSample >= finalSample &&
        session.nextFrame * 1000 / fps >= session.dueMs - 0.001)
      void finishVideo(session);
  }

  function pumpLive(session) {
    if (session.sealing) return;

    const start = session.segmentStart;
    const end = start + segmentMs;
    const finalSample = end * sampleRate / 1000;
    const finalFrame = end * fps / 1000;
    const playable = session.newestAnnouncedMs - bufferMs;
    if (playable > start + 3 * segmentMs) {
      // A stalled encoder has no reason to work through seconds of obsolete frames.
      fail(session, 'Camera encoder fell behind.', 'overloaded');
      return;
    }

    while (session.videoEncoder.encodeQueueSize < 3 && session.nextFrame < finalFrame) {
      const ms = session.nextFrame * 1000 / fps;
      if (ms > playable) break;
      session.nextFrame++;
      const frame = videoFrame(session, ms, Math.round((ms - start) * 1000));
      try { session.videoEncoder.encode(frame, { keyFrame: ms === start }); }
      finally { frame.close(); }
    }
    while (session.audioEncoder.encodeQueueSize < 4 && session.nextSample < finalSample &&
        session.nextSample * 1000 / sampleRate <= playable)
      mixPacket(session, end, start);

    if (session.nextFrame === finalFrame && session.nextSample === finalSample)
      void sealLiveSegment(session, end);
  }

  async function sealLiveSegment(session, end) {
    session.sealing = true;
    try {
      await Promise.all([session.videoEncoder.flush(), session.audioEncoder.flush()]);
      if (current !== session) return;

      const firstVideo = session.chunks.find(chunk => chunk.track === 1);
      if (!firstVideo?.key || firstVideo.ms !== 0)
        throw new Error('Camera segment has no initial keyframe.');
      const blob = makeWebm({ chunks: session.chunks, dueMs: segmentMs, opusHead: session.opusHead });
      if (blob.size > segmentLimit) throw new Error('Camera segment exceeds its size limit.');
      if (!session.sending) {
        session.sending = true;
        void window.cameraResult(blob).finally(() => { session.sending = false; });
      }

      session.videoEncoder.close();
      session.audioEncoder.close();
      session.bytes = 0;
      session.chunks = [];
      session.opusHead = null;
      session.segmentStart = end;
      openEncoders(session);
      session.sealing = false;
    } catch (error) {
      fail(session, error);
    }
  }

  async function addFrame(session, { slot, ms, captions = [] }) {
    if (!Number.isInteger(slot) || !Number.isFinite(ms) || ms < 0 || !session.live && ms >= limitMs || session.dueMs != null) return;
    session.newestAnnouncedMs = Math.max(session.newestAnnouncedMs, ms);
    if (session.video && !session.live)
      window.camera?.elapsed?.(session.newestAnnouncedMs);
    if (session.frameLoads >= maxFrameLoads) return;
    session.frameLoads++;
    try {
      const image = await decodeImage(session, slot);
      if (!image) return;
      if (current !== session || ms + 0.1 < session.presentedMs) {
        image.close?.();
        return;
      }
      if (!session.video) {
        try {
          if (session.newestPhoto >= 0) return;
          clearTimeout(session.firstFrameTimeout);
          session.newestPhoto = slot;
          await jpeg(session, image);
        } finally {
          image.close?.();
        }
        return;
      }
      const queue = session.frames;
      const entry = { ms, image, captions };
      if (!queue.length || ms >= queue[queue.length - 1].ms) queue.push(entry);
      else queue.splice(queue.findIndex(x => x.ms > ms), 0, entry);
      if (queue.length > 10) queue.shift().image.close?.();
      if (!session.receivedFrame) {
        clearTimeout(session.firstFrameTimeout);
        session.receivedFrame = true;
        session.firstFrameTimeout = setTimeout(() => {
          if (current !== session || session.videoEncoder) return;
          try { beginVideo(session); }
          catch (error) { fail(session, error); }
        }, bufferMs);
      }
    } catch (error) {
      if (!session.video) fail(session, error);
    } finally {
      session.frameLoads--;
    }
  }

  function evictSound(session, protectedId) {
    for (const [id, entry] of session.assets) {
      if (id === protectedId || entry.loading) continue;
      session.assets.delete(id);
      session.pcmSamples -= entry.length;
      session.notes = session.notes.filter(note => note.id !== id);
      return true;
    }
    return false;
  }

  function loadSound(session, id) {
    if (session.audioLoads >= maxAudioLoads) return null;
    if (session.assets.size >= 128 && !(session.live && evictSound(session, id))) return null;
    if (session.pcmSamples >= maxPcmSamples && !session.live) return null;

    session.audioLoads++;
    const entry = { loading: true, length: 0 };
    entry.promise = getBytes(`sound.ogg?id=${id}`).then(bytes => session.decoder.decodeAudioData(bytes)).then(audio => {
      if (current !== session || audio.length > maxPcmSamples) return null;
      if (session.live) {
        while (audio.length > maxPcmSamples - session.pcmSamples && evictSound(session, id)) {}
      }
      if (audio.length > maxPcmSamples - session.pcmSamples) return null;

      const samples = new Float32Array(audio.length);
      const channels = audio.numberOfChannels;
      for (let channel = 0; channel < channels; channel++) {
        const pcm = audio.getChannelData(channel);
        for (let i = 0; i < pcm.length; i++) samples[i] += pcm[i] / channels;
      }
      entry.length = samples.length;
      session.pcmSamples += samples.length;
      return samples;
    }).catch(() => null).finally(() => {
      entry.loading = false;
      session.audioLoads--;
    });
    session.assets.set(id, entry);
    return entry;
  }

  async function addSound(session, ev) {
    if (!Number.isInteger(ev.id) || !Number.isFinite(ev.gain) || !Array.isArray(ev.notes) ||
        session.notes.length >= 512 || session.soundRequests >= maxSoundRequests) return;
    const entry = session.assets.get(ev.id) ?? loadSound(session, ev.id);
    if (!entry) return;

    session.soundRequests++;
    const samples = await entry.promise.finally(() => session.soundRequests--);
    if (!samples || current !== session || session.assets.get(ev.id) !== entry) return;

    for (const note of ev.notes) {
      if (!Number.isFinite(note.ms) || note.ms < 0 || !session.live && note.ms >= limitMs ||
          !Number.isFinite(note.pitch) || note.pitch < 0.05 || note.pitch > 8 || session.notes.length >= 512) continue;
      const start = Math.round(note.ms * sampleRate / 1000);
      const end = start + Math.floor(samples.length / note.pitch);
      if (end > session.nextSample) session.notes.push({ id: ev.id, samples, start, end, pitch: note.pitch, gain: ev.gain });
    }
  }

  function event(ev) {
    const session = current;
    if (!session || !ev) return;
    if (ev.type === 'invalid') {
      fail(session, 'Камера потеряла доступ к съёмке.', 'view-lost');
    } else if (ev.type === 'frame') {
      void addFrame(session, ev);
    } else if (session.video && ev.type === 'sound') {
      void addSound(session, ev);
    } else if (session.video && ev.type === 'music') {
      session.music?.change(ev);
    }
  }

  function stop(durationMs) {
    const session = current;
    if (!session?.video || session.live || session.dueMs != null) return;
    if (session.newestAnnouncedMs < 0) {
      fail(session, 'Камера не получила изображение.', 'no-frame');
      return;
    }
    // A readback can still be in flight on the last tick. Hold the last
    // image through the server's end time, rounded to whole video frames.
    const frameCount = durationMs > 0 ? Math.max(1, Math.round(durationMs * fps / 1000))
      : Math.round(session.newestAnnouncedMs * fps / 1000) + 1;
    session.dueMs = Math.min(limitMs, frameCount * 1000 / fps);
  }

  window.cameraCodec = { start, event, stop, cancel };
})();
