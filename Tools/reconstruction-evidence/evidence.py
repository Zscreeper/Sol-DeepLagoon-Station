"""Read-only, same-origin clip viewer. Runs behind the evidence nginx location."""
import asyncio
import base64
from dataclasses import dataclass
from hashlib import sha256
import json
import math
import os
from pathlib import Path
import re
import secrets
import stat
import time
from urllib.parse import urlencode

from aiohttp import ClientError, ClientSession, ClientTimeout, web


ORIGIN = "https://deep-lagoon-ss14.ru"
ROOT = "/evidence/"
CALLBACK = ORIGIN + ROOT + "callback"
DISCORD = "https://discord.com/api/v10"
SCOPE = "guilds.members.read"
FLOW_COOKIE = "__Secure-dl-evidence-flow"
VIEW_COOKIE = "__Secure-dl-evidence-view"
FLOW_SECONDS, VIEW_SECONDS, RECHECK_SECONDS = 180, 300, 30
MAX_CLIP = 16 * 1024 * 1024
MAX_TTL_MS = 168 * 60 * 60 * 1000
MAX_SESSIONS = 512
FRAME_KEYS = frozenset("at map x y radius markers events inventory".split())
MARKER_KEYS = frozenset("id shape x y angle name count parent".split())
EVENT_KEYS = frozenset("time tick kind actor subject target source map x y endX endY text link related".split())
# Pinned to the append-only TraceShape and TraceKind enums. A new type requires
# an explicit publication decision here before the raw file may leave the server.
PUBLIC_SHAPES = frozenset(range(13)) - {2}  # Ghost
PARTICIPANTS = {1, 3, 4}  # Person, Body, Npc
PUBLIC_KINDS = {1, 4, 5, *range(11, 20), 22, 23, 24, *range(26, 52), 55}
CHAT_PREFIXES = tuple(name + " · " for name in (
    "Речь", "Шёпот", "Эмоция", "Личное сообщение", "Коллективный разум", "Телепатия",
    "Радио", "Телефон", "КПК", "Комментарий к лоту",
))
STATIC = Path(__file__).with_name("static")
HEADERS = {
    "Cache-Control": "private, no-store, max-age=0",
    "Pragma": "no-cache",
    "Referrer-Policy": "no-referrer",
    "X-Content-Type-Options": "nosniff",
    "X-Frame-Options": "DENY",
    "Cross-Origin-Resource-Policy": "same-origin",
    "Content-Security-Policy": (
        "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; "
        "base-uri 'none'; frame-ancestors 'none'; form-action 'none'; object-src 'none'"
    ),
}


@dataclass(frozen=True)
class Config:
    directory: Path
    client_id: str
    client_secret: str
    guild: str

    def __post_init__(self):
        if not self.directory.is_absolute() or not self.directory.is_dir() or self.directory.is_symlink():
            raise ValueError("EVIDENCE_DIR must be an existing absolute directory")
        if not self.client_secret or any(not re.fullmatch(r"[0-9]{1,20}", x) for x in (self.guild, self.client_id)):
            raise ValueError("Set the Discord application ID, secret and guild ID")


@dataclass(frozen=True)
class Flow:
    until: float
    digest: str
    state: str
    verifier: str


@dataclass
class Session:
    until: float
    digest: str
    ticket: str
    bearer: str
    checked: float
    claimed: bool = False
    expires: int = 0
    stamp: tuple | None = None


def nonce():
    return secrets.token_urlsafe(32)


def b64(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def digest_token(token):
    if not isinstance(token, str) or not re.fullmatch(r"[A-Za-z0-9_-]{43}", token):
        raise ValueError()
    if b64(base64.urlsafe_b64decode(token + "=")) != token:
        raise ValueError()
    return sha256(token.encode("ascii")).hexdigest()


def stamp(info):
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns


def unique_fields(pairs):
    # We serve the exact reviewed bytes. Don't let a second key hide data from validation.
    fields = dict(pairs)
    if len(fields) != len(pairs):
        raise ValueError()
    return fields


def public_text(value):
    return isinstance(value, str) and "/evidence/#" not in value.lower()


def finite(value):
    return type(value) in (float, int) and -3.403e38 < value < 3.403e38 and math.isfinite(value)


def validate_frames(frames):
    previous, area = None, None
    for frame in frames:
        if (not isinstance(frame, dict) or frame.keys() != FRAME_KEYS or type(frame["at"]) is not int
                or type(frame["map"]) is not int or frame["map"] <= 0
                or not finite(frame["x"]) or not finite(frame["y"])
                or type(frame["radius"]) is not int or not 4 <= frame["radius"] <= 24
                or not isinstance(frame["markers"], list) or len(frame["markers"]) > 3500
                or not isinstance(frame["events"], list) or not isinstance(frame["inventory"], dict)):
            raise ValueError()
        region = frame["map"], frame["x"], frame["y"], frame["radius"]
        if previous is not None and (not 0 < frame["at"] - previous <= 1000 or region != area):
            raise ValueError()
        area = region

        def inside(x, y):
            # C# clips trajectories at the boundary with single-precision coordinates.
            radius = frame["radius"] + 0.001
            return finite(x) and finite(y) and abs(x - frame["x"]) <= radius and abs(y - frame["y"]) <= radius

        participants = set()
        for marker in frame["markers"]:
            if (not isinstance(marker, dict) or marker.keys() != MARKER_KEYS
                    or any(type(marker[k]) is not int for k in ("id", "shape", "count", "parent"))
                    or marker["shape"] not in PUBLIC_SHAPES or not public_text(marker["name"])
                    or marker["shape"] == 6 and marker["name"].startswith(("ATAM-", "ATAG-"))
                    or not finite(marker["angle"]) or not inside(marker["x"], marker["y"])):
                raise ValueError()
            if marker["id"] and marker["shape"] in PARTICIPANTS:
                participants.add(marker["id"])
        owners = {str(uid) for uid in participants}
        if any(owner not in owners or not isinstance(items, list)
               or len(items) > 300 or not all(map(public_text, items))
               for owner, items in frame["inventory"].items()):
            raise ValueError()
        for event in frame["events"]:
            if (not isinstance(event, dict) or event.keys() != EVENT_KEYS
                    or any(type(event[k]) is not int for k in ("time", "tick", "kind", "actor", "subject",
                                                             "target", "source", "map", "link", "related"))
                    or event["map"] != frame["map"] or not 0 <= frame["at"] - event["time"] < 1000
                    or previous is not None and event["time"] <= previous
                    or not inside(event["x"], event["y"]) or not inside(event["endX"], event["endY"])
                    or not public_text(event["text"]) or event["kind"] not in PUBLIC_KINDS):
                raise ValueError()
            if event["kind"] in (47, 48, 49) and event["actor"] not in participants:
                raise ValueError()
            if event["kind"] == 47 and not event["text"].startswith(CHAT_PREFIXES):
                raise ValueError()
            if event["kind"] == 22 and event["text"] not in ("Рынок", "распаковка", "начальное снаряжение"):
                raise ValueError()
        previous = frame["at"]


def read_clip(directory, digest, expected=None):
    """Use only canonical names. Neither a link nor a FIFO may become a clip."""
    if not re.fullmatch(r"[0-9a-f]{64}", digest):
        raise ValueError()
    path = directory / (digest + ".json")
    before = path.lstat()
    if not stat.S_ISREG(before.st_mode) or not 0 < before.st_size <= MAX_CLIP or before.st_nlink != 1:
        raise ValueError()
    if expected is not None:
        if stamp(before) != expected:
            raise ValueError()
        return None

    flags = os.O_RDONLY | getattr(os, "O_NOFOLLOW", 0) | getattr(os, "O_NONBLOCK", 0) | getattr(os, "O_BINARY", 0)
    with os.fdopen(os.open(path, flags), "rb") as stream:
        opened = stamp(os.fstat(stream.fileno()))
        # Windows may return birth time for lstat().st_ctime and change time
        # for fstat(). Compare both full path stamps again after reading.
        if opened != stamp(before) and (os.name != "nt" or opened[:-1] != stamp(before)[:-1]):
            raise ValueError()
        raw = stream.read(MAX_CLIP + 1)
    if len(raw) != before.st_size:
        raise ValueError()
    clip = json.loads(raw.decode("utf-8"), object_pairs_hook=unique_fields)
    if not isinstance(clip, dict) or set(clip) != {"expires", "round", "frames"}:
        raise ValueError()
    frames = clip["frames"]
    if (type(clip["expires"]) is not int or not 0 < clip["expires"] - time.time_ns() // 1_000_000 <= MAX_TTL_MS
            or type(clip["round"]) is not int or not isinstance(frames, list) or not 1 <= len(frames) <= 60):
        raise ValueError()
    validate_frames(frames)
    if stamp(path.lstat()) != stamp(before):
        raise ValueError()
    return raw, stamp(before), clip["expires"]


class Discord:
    def __init__(self, config):
        self.config = config

    async def exchange(self, code, verifier):
        form = {
            "client_id": self.config.client_id, "client_secret": self.config.client_secret,
            "grant_type": "authorization_code", "redirect_uri": CALLBACK,
            "code": code, "code_verifier": verifier,
        }
        async with ClientSession(timeout=ClientTimeout(total=8)) as http:
            async with http.post(DISCORD + "/oauth2/token", data=form, allow_redirects=False) as response:
                if response.status != 200:
                    return None
                data = await response.json()
                if not isinstance(data, dict) or SCOPE not in str(data.get("scope", "")).split():
                    return None
                return data.get("access_token")

    async def member(self, bearer):
        url = DISCORD + "/users/@me/guilds/" + self.config.guild + "/member"
        async with ClientSession(timeout=ClientTimeout(total=8)) as http:
            async with http.get(url, headers={"Authorization": "Bearer " + bearer}, allow_redirects=False) as response:
                if response.status != 200:
                    return False
                data = await response.json()
                return isinstance(data, dict) and isinstance(data.get("roles"), list) and not data.get("pending")


def set_cookie(response, name, value, seconds):
    response.set_cookie(name, value, path=ROOT, max_age=seconds, secure=True, httponly=True, samesite="Lax")


def unavailable(status=403):
    return web.json_response({"error": "unavailable"}, status=status)


def matches(actual, expected):
    return isinstance(actual, str) and actual.isascii() and secrets.compare_digest(actual, expected)


@web.middleware
async def private(request, handler):
    # No exception, URL, callback parameter or file path is sent to the browser or logger.
    try:
        if request.method == "POST" and (request.headers.get("Origin") != ORIGIN
                or request.content_type != "application/json" or request.query_string):
            response = unavailable()
        else:
            response = await handler(request)
    except web.HTTPException as exc:
        response = unavailable(exc.status)
    except Exception:
        response = unavailable(503)
    response.headers.update(HEADERS)
    return response


def create_app(config, discord=None):
    discord = discord or Discord(config)
    app = web.Application(middlewares=[private], client_max_size=1024)
    flows, sessions = {}, {}
    readers = asyncio.Semaphore(2)

    async def expire(_):
        async def purge():
            while True:
                await asyncio.sleep(15)
                now = time.monotonic()
                for table in (flows, sessions):
                    for key in [key for key, value in table.items() if value.until <= now]:
                        del table[key]
        task = asyncio.create_task(purge())
        try:
            yield
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)
            sessions.clear()
            flows.clear()

    app.cleanup_ctx.append(expire)

    async def start(request):
        try:
            digest = digest_token((await request.json()).get("token"))
        except (ValueError, AttributeError):
            return unavailable(400)
        if len(flows) >= MAX_SESSIONS:
            return unavailable(429)
        # No file lookup before membership verification. The secret fragment
        # never enters the OAuth URL, state, session cookie or application logs.
        key = nonce()
        flow = Flow(time.monotonic() + FLOW_SECONDS, digest, nonce(), nonce())
        flows[key] = flow
        params = dict(response_type="code", client_id=config.client_id, redirect_uri=CALLBACK,
                      scope=SCOPE, state=flow.state, code_challenge_method="S256",
                      code_challenge=b64(sha256(flow.verifier.encode("ascii")).digest()))
        response = web.json_response({"url": "https://discord.com/oauth2/authorize?" + urlencode(params)})
        set_cookie(response, FLOW_COOKIE, key, FLOW_SECONDS)
        return response

    async def callback(request):
        key = request.cookies.get(FLOW_COOKIE)
        flow = flows.get(key)
        query = request.query
        failed = web.Response(status=303, headers={"Location": ROOT + "#denied"})
        if (not flow or flow.until <= time.monotonic() or not matches(query.get("state"), flow.state)
                or query.get("iss", "https://discord.com") != "https://discord.com"):
            return failed
        del flows[key]
        set_cookie(failed, FLOW_COOKIE, "", 0)
        code = query.get("code")
        if not code or "error" in query or len(sessions) >= MAX_SESSIONS:
            return failed
        try:
            bearer = await discord.exchange(code, flow.verifier)
            if not isinstance(bearer, str) or not bearer or not await discord.member(bearer):
                return failed
        except (TimeoutError, ClientError, ValueError):
            return failed
        now = time.monotonic()
        sid, ticket = nonce(), nonce()
        sessions[sid] = Session(now + VIEW_SECONDS, flow.digest, ticket, bearer, now)
        response = web.Response(status=303, headers={"Location": ROOT + "#view." + ticket})
        set_cookie(response, FLOW_COOKIE, "", 0)
        set_cookie(response, VIEW_COOKIE, sid, VIEW_SECONDS)
        return response

    async def view(request):
        sid = request.cookies.get(VIEW_COOKIE)
        session = sessions.get(sid)
        if session is None or session.until <= time.monotonic():
            return unavailable()
        try:
            if not matches((await request.json()).get("ticket"), session.ticket):
                return unavailable()
        except (ValueError, AttributeError):
            return unavailable(400)
        action = request.match_info["action"]
        if action == "close":
            sessions.pop(sid, None)
            response = web.Response(status=204)
            set_cookie(response, VIEW_COOKIE, "", 0)
            return response
        if action == "status" and session.stamp is None:
            return unavailable()
        if action == "clip":
            # Claim the only download before yielding for Discord or disk I/O.
            if session.claimed:
                return unavailable()
            session.claimed = True
        try:
            if time.monotonic() - session.checked >= RECHECK_SECONDS:
                if not await discord.member(session.bearer):
                    raise ValueError()
                session.checked = time.monotonic()
            async with readers:
                if action == "clip":
                    raw, session.stamp, session.expires = await asyncio.to_thread(read_clip, config.directory, session.digest)
                elif action == "status":
                    await asyncio.to_thread(read_clip, config.directory, session.digest, session.stamp)
                    raw = None
                else:
                    return unavailable()
        except (ValueError, OSError, RecursionError, TimeoutError, ClientError):
            sessions.pop(sid, None)
            return unavailable(410)
        remaining = min(int((session.until - time.monotonic()) * 1000), session.expires - time.time_ns() // 1_000_000)
        if remaining <= 0 or sessions.get(sid) is not session:
            sessions.pop(sid, None)
            return unavailable(410)
        if raw is None:
            return web.json_response({"remaining": remaining})
        return web.Response(body=raw, content_type="application/json", headers={"X-Remaining-Ms": str(remaining)})

    async def asset(request):
        filename = request.match_info["file"] or "index.html"
        return web.Response(body=assets[filename], content_type=mimes[filename], charset="utf-8")

    mimes = {"index.html": "text/html", "viewer.js": "text/javascript", "viewer.css": "text/css"}
    assets = {name: (STATIC / name).read_bytes() for name in mimes}
    app.router.add_get(ROOT + r"{file:|viewer\.js|viewer\.css}", asset)
    app.router.add_post(ROOT + "start", start)
    app.router.add_get(ROOT + "callback", callback, allow_head=False)
    app.router.add_post(ROOT + "{action:clip|status|close}", view)
    return app


if __name__ == "__main__":
    cfg = Config(Path(os.environ["EVIDENCE_DIR"]), os.environ["DISCORD_CLIENT_ID"],
                 os.environ["DISCORD_CLIENT_SECRET"], os.environ["DISCORD_GUILD_ID"])
    web.run_app(create_app(cfg), host="127.0.0.1", port=18734, access_log=None, print=None)
