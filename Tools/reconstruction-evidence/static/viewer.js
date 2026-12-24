"use strict";

const $ = id => document.getElementById(id);
let fragment = location.hash.slice(1);
history.replaceState(null, "", "/evidence/");
let clip, ticket, timeout, watch, timer, deadline, playing = false;
let index = 0, selected = 0, highlighted, zoom = 1, offsetX = 0, offsetY = 0, drag;
const canvas = $("scene"), ctx = canvas.getContext("2d");
const clock = new Intl.DateTimeFormat("ru-RU", {
  timeZone: "Europe/Moscow", hour: "2-digit", minute: "2-digit", second: "2-digit"
});
const shapeNames = ["Объект", "Игрок", "Призрак", "Тело", "NPC", "Предмет", "Грид", "Стена",
  "Окно", "Дверь", "Оборудование", "Пол", "Препятствие"];
const colors = ["#9ab2c5", "#62e2ce", "#c5bafa", "#f495a0", "#80b9ff", "#f0c77e", "#6f8fa6",
  "#456079", "#65b3d2", "#ac9964", "#9aa7bf", "#1a3142", "#354c61"];
const doorStates = ["Закрыта", "Закрывается", "Открыта", "Открывается", "Заварена", "Отказ в доступе", "Взлом"];
const descriptions = [
  "Появление", "Удаление", "Грид", "Пол", "Дверь", "Движение", "Подключение", "Отключение",
  "Пробел", "Продолжение", "Запись", "Помещено", "Извлечено", "Поднято", "Выпущено из рук",
  "Количество", "Разделение", "Объединение", "Создание", "Расход", "Хранение", "Восстановление",
  "Происхождение", "Боеприпасы", "Передача", "Связь", "Команда на залп", "Отказ в стрельбе",
  "Выстрел", "Запуск", "Луч", "Смена курса", "Контакт", "Отражение", "Пробитие", "Урон",
  "Конец полёта", "Взрыв", "Воздействие взрыва", "Открытие", "Закрытие", "Действие", "Отказ",
  "Заказ", "Оплата", "Выдача", "Возврат", "Сообщение", "Документ", "Объявление", "Рынок",
  "Перемещение", "Контрольная точка", "Ячейка грида", "Метка", "Путь снаряда по точкам"
];
const combat = {
  attempt: 26, denied: 27, aim: 28, projectile: 29, ray: 30, turn: 31, impact: 32, reflect: 33,
  pierce: 34, damage: 35, end: 36, explosion: 37, blast: 38, segment: 55
};
const frame = () => clip.frames[index];
const visible = () => frame().markers.filter(m => m.id > 0);
const formatSeconds = seconds => Math.floor(seconds / 60) + "∶" + String(seconds % 60).padStart(2, "0");

async function post(path, body) {
  const response = await fetch(path, {
    method: "POST", headers: {"Content-Type": "application/json"}, body: JSON.stringify(body),
    cache: "no-store", credentials: "same-origin", referrerPolicy: "no-referrer",
    redirect: "error", signal: AbortSignal.timeout(12000)
  });
  if (!response.ok) throw new Error("unavailable");
  return response;
}

function stop() {
  clearTimeout(timer);
  playing = false;
  $("play").textContent = "Смотреть";
}

function lock(message) {
  stop();
  clearTimeout(watch);
  clearTimeout(timeout);
  ticket = clip = highlighted = drag = null;
  fragment = "";
  $("review").hidden = $("leave").hidden = $("login").hidden = true;
  $("gate").hidden = false;
  $("message").textContent = message;
  for (const id of ["round", "inventory", "objects", "events", "clock", "location", "total", "info", "remaining", "elapsed"])
    $(id).replaceChildren();
  canvas.width = canvas.width;
}

const expired = () => lock("Доступ завершён или запись недоступна. Откройте исходную ссылку, чтобы проверить доступ заново.");

async function verify() {
  if (!ticket) return;
  const current = ticket;
  try {
    const started = performance.now();
    const status = await (await post("status", {ticket})).json();
    if (ticket === current) schedule(started, status.remaining);
  } catch {
    if (ticket === current) expired();
  }
}

function schedule(started, remaining) {
  clearTimeout(timeout);
  clearTimeout(watch);
  deadline = started + remaining;
  const left = Math.floor(deadline - performance.now());
  if (!Number.isFinite(left) || left <= 0) return expired();
  $("remaining").textContent = "Доступ ещё " + formatSeconds(Math.ceil(left / 1000));
  timeout = setTimeout(expired, left);
  watch = setTimeout(verify, 5000);
}

async function openClip() {
  const current = ticket, started = performance.now();
  try {
    const response = await post("clip", {ticket});
    const result = await response.json();
    if (ticket !== current) return;
    clip = result;
    $("round").textContent = "Раунд №" + clip.round;
    $("seek").max = clip.frames.length - 1;
    $("play").disabled = clip.frames.length <= 1;
    $("review").hidden = $("leave").hidden = false;
    $("gate").hidden = true;
    selectFrame(0);
    schedule(started, Number(response.headers.get("X-Remaining-Ms")));
  } catch { expired(); }
}

function draw() {
  if (!clip) return;
  const f = frame(), w = canvas.clientWidth, h = canvas.clientHeight;
  const dpr = Math.min(devicePixelRatio || 1, 2);
  if (!w || !h || !(f.radius > 0)) return;
  const unit = Math.min(w, h) * .46 / f.radius * zoom;
  canvas.width = Math.round(w * dpr);
  canvas.height = Math.round(h * dpr);
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  const x = n => (n - f.x) * unit + w / 2 + offsetX;
  const y = n => (f.y - n) * unit + h / 2 + offsetY;
  const circle = (a, b, r, color, fill = true) => {
    ctx.beginPath();
    ctx.arc(a, b, r, 0, 2 * Math.PI);
    if (fill) { ctx.fillStyle = color; ctx.fill(); }
    else { ctx.strokeStyle = color; ctx.stroke(); }
  };
  ctx.lineWidth = 1;
  ctx.strokeStyle = "#112431";
  const step = Math.max(1, Math.ceil(26 / unit)) * unit;
  ctx.beginPath();
  for (let a = x(0) % step; a < w; a += step) { ctx.moveTo(a, 0); ctx.lineTo(a, h); }
  for (let b = y(0) % step; b < h; b += step) { ctx.moveTo(0, b); ctx.lineTo(w, b); }
  ctx.stroke();

  // Floor, hull, equipment, then people. Grid rotations are radians in a Y-up world.
  for (const shapes of [[11], [7, 8, 9, 12], [0, 5, 6, 10], [1, 2, 3, 4]]) {
    for (const m of f.markers) {
      if (!shapes.includes(m.shape)) continue;
      const a = x(m.x), b = y(m.y), c = colors[m.shape];
      if (a < -unit || a > w + unit || b < -unit || b > h + unit) continue;
      ctx.save();
      ctx.translate(a, b);
      ctx.rotate(-m.angle);
      ctx.fillStyle = c;
      if (m.shape === 9 && m.count === 2) {
        ctx.fillRect(-unit / 2, -unit * .22, unit * .15, unit * .44);
        ctx.fillRect(unit * .35, -unit * .22, unit * .15, unit * .44);
      } else if ([7, 8, 9, 11, 12].includes(m.shape)) {
        const thickness = m.shape === 8 ? .25 : m.shape === 9 ? .45 : 1;
        ctx.fillRect(-unit / 2, -unit * thickness / 2, unit + .25, unit * thickness + .25);
      } else if (m.shape >= 1 && m.shape <= 4) {
        const r = Math.max(unit * .33, 4);
        circle(0, 0, r + 1.4, "#06111b");
        circle(0, 0, r, c);
        ctx.fillStyle = "#eefbff";
        ctx.fillRect(-1.3, r - 1, 2.6, 4);
      } else {
        const size = Math.max(unit * .33, 4);
        if (m.shape === 5) ctx.rotate(Math.PI / 4);
        ctx.fillRect(-size / 2, -size / 2, size, size);
      }
      ctx.restore();
    }
  }

  for (const e of f.events) {
    if (e.map !== f.map) continue;
    if (e.kind === 5) {
      ctx.globalAlpha = e.subject === selected || highlighted === e ? .97 : .4;
      ctx.lineWidth = e.subject === selected ? 2 : 1;
      ctx.strokeStyle = colors[1];
      ctx.beginPath();
      ctx.moveTo(x(e.x), y(e.y));
      ctx.lineTo(x(e.endX), y(e.endY));
      ctx.stroke();
      continue;
    }
    if (e.kind !== combat.segment && (e.kind < combat.aim || e.kind > combat.blast)) continue;
    const a = x(e.x), b = y(e.y), dx = x(e.endX) - a, dy = y(e.endY) - b;
    const focus = e === highlighted || (highlighted?.link && highlighted.link === e.link);
    ctx.globalAlpha = !highlighted || focus ? .97 : .28;
    ctx.lineWidth = focus ? 3 : 1.5;
    if ([combat.aim, combat.ray, combat.projectile, combat.turn, combat.segment].includes(e.kind)) {
      const arrow = e.kind === combat.projectile || e.kind === combat.turn;
      const scale = arrow ? Math.min(1, 32 / Math.max(1, Math.hypot(dx, dy))) : 1;
      const endX = a + dx * scale, endY = b + dy * scale;
      ctx.strokeStyle = e.kind === combat.aim ? "#adb8ce" : e.kind === combat.ray ? "#ffe164" : "#ffad69";
      ctx.setLineDash(e.kind === combat.aim ? [4, 5] : []);
      ctx.beginPath();
      ctx.moveTo(a, b);
      ctx.lineTo(endX, endY);
      if (arrow) {
        const dir = Math.atan2(dy, dx);
        for (const d of [-.5, .5]) {
          ctx.moveTo(endX, endY);
          ctx.lineTo(endX - 6 * Math.cos(dir + d), endY - 6 * Math.sin(dir + d));
        }
      }
      ctx.stroke();
      ctx.setLineDash([]);
    } else if ([combat.impact, combat.pierce, combat.reflect, combat.explosion].includes(e.kind)) {
      circle(a, b, e.kind === combat.explosion ? 12 : 5, "#ff917a", false);
      circle(a, b, 2, "#ffad69");
    } else if (focus && e.kind === combat.blast) {
      circle(a + dx, b + dy, 5, "#ff917a", false);
    } else if (focus) {
      circle(a, b, 5, "#fff", false);
    }
  }
  ctx.globalAlpha = 1;
  const m = selected && f.markers.find(item => item.id === selected);
  if (!m) return;
  const a = x(m.x), b = y(m.y);
  ctx.lineWidth = 2;
  circle(a, b, Math.max(unit * .56, 9), "#ffffff", false);
  ctx.font = "600 13px system-ui";
  const label = (m.name || shapeNames[m.shape]).slice(0, 44);
  const width = Math.min(w - 12, ctx.measureText(label).width + 16);
  const left = Math.max(6, Math.min(w - width - 6, a - width / 2)), top = Math.max(6, b - 42);
  ctx.fillStyle = "#08141ff2";
  ctx.fillRect(left, top, width, 23);
  ctx.fillStyle = "#ddf7ff";
  ctx.fillText(label, left + 8, top + 16, width - 16);
}

function details() {
  const f = frame(), m = visible().find(marker => marker.id === selected);
  $("objects").value = String(m?.id || 0);
  $("only").disabled = !m;
  if (!m) $("only").checked = false;
  $("info").textContent = m ? [shapeNames[m.shape], "#" + m.id, m.x.toFixed(1) + ", " + m.y.toFixed(1),
    m.shape === 9 ? doorStates[m.count] : m.shape === 5 && m.count > 0 ? m.count + " шт." : ""].filter(Boolean).join(" · ") : "Выберите объект в списке или на карте.";
  $("inventory").replaceChildren();
  if (m) {
    const items = f.inventory[String(m.id)];
    const rows = items ? items.length ? items : ["Инвентарь пуст"] : ["Нет данных об инвентаре"];
    for (const row of rows) {
      const li = document.createElement("li");
      li.textContent = row;
      $("inventory").append(li);
    }
  }
  const events = $("only").checked ? f.events.filter(e => [e.actor, e.subject, e.target, e.source].includes(selected)) : f.events;
  const names = new Map(f.markers.filter(m => m.id).map(m => [m.id, m.name]));
  const name = id => names.get(id) ? names.get(id) + " #" + id : "#" + id;
  $("events").replaceChildren();
  $("total").textContent = events.length;
  if (!events.length) $("events").textContent = "Нет событий в этом кадре.";
  function addEvent(e) {
    const button = document.createElement("button"), time = document.createElement("time");
    time.textContent = clock.format(e.time) + " · тик " + e.tick;
    const title = descriptions[e.kind] || "Событие №" + e.kind;
    const people = [e.actor, e.subject, e.target, e.source].filter((id, i, ids) => id && ids.indexOf(id) === i);
    const lines = [title, e.text, people.map(name).join(" · ")].filter(Boolean);
    button.append(time, document.createTextNode(lines.join("\n")));
    button.onclick = () => {
      stop();
      highlighted = e;
      $("events").querySelector(".active")?.classList.remove("active");
      button.classList.add("active");
      draw();
    };
    $("events").append(button);
  }
  // A short firefight can still contain thousands of contacts in a single frame.
  let offset = 0;
  function appendPage() {
    const end = Math.min(offset + 100, events.length);
    while (offset < end) addEvent(events[offset++]);
    if (offset >= events.length) return;
    const more = document.createElement("button");
    more.textContent = "Показать ещё · осталось " + (events.length - offset);
    more.onclick = () => { more.remove(); appendPage(); };
    $("events").append(more);
  }
  appendPage();
  draw();
}

function selectFrame(i) {
  if (!clip) return;
  index = Math.max(0, Math.min(clip.frames.length - 1, i));
  const f = frame();
  $("clock").textContent = clock.format(f.at);
  $("location").textContent = "Карта " + f.map;
  $("seek").value = index;
  $("prev").disabled = index === 0;
  $("next").disabled = index === clip.frames.length - 1;
  $("elapsed").textContent = [f, clip.frames.at(-1)].map(k =>
    formatSeconds(Math.round((k.at - clip.frames[0].at) / 1000))).join(" / ");
  highlighted = null;
  const markers = visible().sort((a, b) => a.shape - b.shape || a.id - b.id);
  $("objects").replaceChildren(new Option("Выбрать объект", "0"));
  for (const m of markers) $("objects").add(new Option((m.name || shapeNames[m.shape]) + "  #" + m.id, String(m.id)));
  details();
}

function step() {
  if (index >= clip.frames.length - 1) return stop();
  const delay = (clip.frames[index + 1].at - frame().at) / Number($("rate").value);
  timer = setTimeout(() => { selectFrame(index + 1); step(); }, delay);
}

$("play").onclick = () => {
  if (playing) return stop();
  if (index === clip.frames.length - 1) selectFrame(0);
  playing = true;
  $("play").textContent = "Пауза";
  step();
};
$("rate").onchange = () => { if (playing) { clearTimeout(timer); step(); } };
$("seek").oninput = e => { stop(); selectFrame(Number(e.target.value)); };
$("prev").onclick = () => { stop(); selectFrame(index - 1); };
$("next").onclick = () => { stop(); selectFrame(index + 1); };
$("objects").onchange = e => { selected = Number(e.target.value); highlighted = null; details(); };
$("only").onchange = details;
$("home").onclick = () => { zoom = 1; offsetX = offsetY = 0; draw(); };
$("in").onclick = () => { zoom = Math.min(zoom * 1.5, 8); draw(); };
$("out").onclick = () => { zoom = Math.max(zoom / 1.5, .5); draw(); };
canvas.onpointerdown = e => {
  canvas.setPointerCapture(e.pointerId);
  drag = {x: e.clientX, y: e.clientY, a: offsetX, b: offsetY};
};
canvas.onpointermove = e => {
  if (!drag) return;
  offsetX = drag.a + e.clientX - drag.x;
  offsetY = drag.b + e.clientY - drag.y;
  draw();
};
canvas.onpointercancel = () => { drag = null; };
canvas.onpointerup = e => {
  if (!drag || !clip) return;
  const click = Math.hypot(e.clientX - drag.x, e.clientY - drag.y) <= 5;
  drag = null;
  if (!click) return;
  const f = frame(), bounds = canvas.getBoundingClientRect();
  const unit = Math.min(bounds.width, bounds.height) * .46 / f.radius * zoom;
  const x = (e.clientX - bounds.left - bounds.width / 2 - offsetX) / unit + f.x;
  const y = f.y - (e.clientY - bounds.top - bounds.height / 2 - offsetY) / unit;
  let closest = Math.max(.7, 10 / unit);
  selected = 0;
  for (const m of visible()) {
    const distance = Math.hypot(m.x - x, m.y - y);
    if (distance < closest) { selected = m.id; closest = distance; }
  }
  highlighted = null;
  details();
};
new ResizeObserver(draw).observe(canvas);
window.addEventListener("keydown", e => {
  if (!clip || e.target.matches("input, select, button")) return;
  if (e.key === "ArrowLeft") $("prev").click();
  if (e.key === "ArrowRight") $("next").click();
  if (e.code === "Space") { e.preventDefault(); $("play").click(); }
});
window.addEventListener("pagehide", () => { if (ticket || fragment) expired(); });
document.addEventListener("visibilitychange", () => {
  if (document.hidden) stop();
  else if (clip) { clearTimeout(watch); verify(); }
});
$("leave").onclick = () => {
  post("close", {ticket}).catch(() => {});
  lock("Просмотр завершён. Чтобы вернуться к записи, откройте исходную ссылку.");
};
$("login").onclick = async () => {
  $("login").disabled = true;
  try {
    const result = await (await post("start", {token: fragment})).json();
    fragment = "";
    location.replace(result.url);
  } catch {
    $("login").disabled = false;
    $("message").textContent = "Не удалось начать вход. Попробуйте ещё раз.";
  }
};

if (/^[a-zA-Z0-9_-]{43}$/.test(fragment)) {
  $("message").textContent = "Просмотр доступен участникам Discord-сервера Deep Lagoon. Войдите, чтобы подтвердить участие.";
  $("login").hidden = false;
} else if (/^view\.[a-zA-Z0-9_-]{43}$/.test(fragment)) {
  ticket = fragment.slice(5);
  fragment = "";
  $("message").textContent = "Загружаем запись…";
  openClip();
} else if (fragment === "denied") {
  lock("Не удалось подтвердить участие в Discord-сервере. Проверьте аккаунт и заново откройте ссылку.");
} else {
  lock("Откройте полную ссылку на фрагмент, которую предоставила администрация.");
}
