import asyncio
import base64
import hashlib
import json
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import AsyncMock, patch
from urllib.parse import parse_qs, urlparse

from aiohttp.test_utils import AioHTTPTestCase

import evidence as ev


TOKEN = base64.urlsafe_b64encode(bytes(range(32))).decode().rstrip("=")
DIGEST = hashlib.sha256(TOKEN.encode()).hexdigest()


def clip_data():
    now = time.time_ns() // 1_000_000
    return {"round": 310, "expires": now + 60_000, "frames": [
        {"at": now, "map": 1, "x": 1, "y": 2, "radius": 4,
         "markers": [{"id": 7, "shape": 1, "x": 1, "y": 2, "angle": 0, "name": "Участник", "count": -1, "parent": 3}],
         "events": [{"time": now, "tick": 243, "kind": 28, "actor": 7, "subject": 12, "target": 25, "source": 0,
                     "map": 1, "x": 1, "y": 2, "endX": 5, "endY": 1, "text": "игрок", "link": 10, "related": 0}],
         "inventory": {"7": ["сломанный датчик"]}}
    ]}


class EvidenceTests(AioHTTPTestCase):
    async def get_application(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        self.file = root / (DIGEST + ".json")
        self.data = clip_data()
        self.file.write_text(json.dumps(self.data), encoding="utf-8")
        self.discord = AsyncMock(spec=ev.Discord)
        self.discord.exchange.return_value = "mock-bearer"
        self.discord.member.return_value = True
        return ev.create_app(ev.Config(root, "1", "dummy", "2"), self.discord)

    async def begin(self):
        reply = await self.client.post("/evidence/start", headers={"Origin": ev.ORIGIN}, json={"token": TOKEN})
        self.assertEqual(reply.status, 200)
        cookie = reply.cookies[ev.FLOW_COOKIE]
        self.assertTrue(cookie["secure"] and cookie["httponly"])
        self.assertEqual(cookie["samesite"], "Lax")
        url = (await reply.json())["url"]
        self.assertNotIn(TOKEN, url)
        self.assertNotIn(DIGEST, url)
        query = parse_qs(urlparse(url).query)
        self.assertEqual(query["scope"], ["guilds.members.read"])
        self.assertEqual(query["code_challenge_method"], ["S256"])
        self.assertEqual(query["redirect_uri"], [ev.CALLBACK])
        self.flow = {ev.FLOW_COOKIE: cookie.value}
        self.params = {"state": query["state"][0], "code": "test-code", "iss": "https://discord.com"}
        self.challenge = query["code_challenge"][0]

    async def callback(self):
        return await self.client.get("/evidence/callback", cookies=self.flow, params=self.params, allow_redirects=False)

    async def login(self):
        await self.begin()
        response = await self.callback()
        self.assertEqual(response.status, 303)
        self.assertTrue(response.headers["Location"].startswith("/evidence/#view."))
        self.assertNotIn(TOKEN, response.headers["Location"])
        self.assertNotIn("mock-bearer", response.headers["Location"])
        verifier = self.discord.exchange.await_args.args[1]
        self.assertEqual(ev.b64(hashlib.sha256(verifier.encode()).digest()), self.challenge)
        self.ticket = response.headers["Location"].split("#view.")[1]
        self.cookie = {ev.VIEW_COOKIE: response.cookies[ev.VIEW_COOKIE].value}

    async def api(self, action, ticket=None):
        return await self.client.post("/evidence/" + action, json={"ticket": ticket or self.ticket},
                                      cookies=self.cookie, headers={"Origin": ev.ORIGIN})

    async def test_assets_and_unknown_routes_never_serve_files_or_cache(self):
        for path, status in [("", 200), ("viewer.js", 200), ("viewer.css", 200),
                             (self.file.name, 404), ("clip", 405), ("evidence.py", 404)]:
            response = await self.client.get("/evidence/" + path)
            self.assertEqual(response.status, status)
            self.assertIn("no-store", response.headers["Cache-Control"])
            self.assertEqual(response.headers["Referrer-Policy"], "no-referrer")
            self.assertIn("frame-ancestors 'none'", response.headers["Content-Security-Policy"])

    async def test_bad_token_origin_or_missing_session(self):
        for value in ("../path", TOKEN + "=", "A" * 42 + "B", None):
            result = await self.client.post("/evidence/start", headers={"Origin": ev.ORIGIN}, json={"token": value})
            self.assertEqual(result.status, 400)
        for route in ("start", "clip", "status", "close"):
            reply = await self.client.post("/evidence/" + route, headers={"Origin": "https://example.org"},
                                           json={"token": TOKEN})
            self.assertEqual(reply.status, 403)
        response = await self.client.post("/evidence/clip", headers={"Origin": ev.ORIGIN}, json={"ticket": TOKEN})
        self.assertEqual(response.status, 403)

    async def test_state_is_bound_to_browser_and_single_use(self):
        await self.begin()
        original = self.flow
        self.flow = {}
        self.assertEqual((await self.callback()).headers["Location"], ev.ROOT + "#denied")
        self.flow = original
        self.params["iss"] = "https://example.org"
        self.assertEqual((await self.callback()).headers["Location"], ev.ROOT + "#denied")
        self.params["iss"] = "https://discord.com"
        state = self.params["state"]
        self.params["state"] = "other"
        self.assertEqual((await self.callback()).headers["Location"], ev.ROOT + "#denied")
        self.discord.exchange.assert_not_called()
        self.params["state"] = state
        self.assertIn(ev.VIEW_COOKIE, (await self.callback()).cookies)
        self.assertNotIn(ev.VIEW_COOKIE, (await self.callback()).cookies)
        self.discord.exchange.assert_awaited_once()

    async def test_non_member_and_discord_outage_fail_closed(self):
        self.discord.member.return_value = False
        for outcome in (None, TimeoutError()):
            self.discord.member.side_effect = outcome
            await self.begin()
            result = await self.callback()
            self.assertNotIn(ev.VIEW_COOKIE, result.cookies)
            self.assertEqual(result.headers["Location"], ev.ROOT + "#denied")

    async def test_clip_is_bound_to_ticket_and_checked_after_revocation(self):
        self.assertEqual(ev.digest_token(TOKEN), DIGEST)
        await self.login()
        self.assertEqual((await self.api("clip", "wrong")).status, 403)
        response = await self.api("clip")
        self.assertEqual(await response.json(), self.data)
        self.assertIn("no-store", response.headers["Cache-Control"])
        self.assertEqual((await self.api("clip")).status, 403)
        self.assertEqual((await self.api("status")).status, 200)
        self.file.unlink()
        self.assertEqual((await self.api("status")).status, 410)
        self.assertEqual((await self.api("status")).status, 403)

    async def test_membership_is_rechecked_and_session_can_be_closed(self):
        await self.login()
        self.assertEqual((await self.api("clip")).status, 200)
        self.discord.member.return_value = False
        with patch.object(ev, "RECHECK_SECONDS", 0):
            self.assertEqual((await self.api("status")).status, 410)
        self.discord.member.return_value = True
        await self.login()
        self.assertEqual((await self.api("close")).status, 204)
        self.assertEqual((await self.api("clip")).status, 403)

    async def test_expired_replaced_or_invalid_file_fails_closed(self):
        await self.login()
        self.assertEqual((await self.api("clip")).status, 200)
        self.file.write_text("{}", encoding="utf-8")
        self.assertEqual((await self.api("status")).status, 410)
        for payload in ("not json", json.dumps(self.data | {"expires": 1}), json.dumps(self.data | {"frames": []}),
                        json.dumps(self.data | {"expires": self.data["expires"] + ev.MAX_TTL_MS}),
                        json.dumps(self.data | {"rawAdminHistory": "not for export"})):
            self.file.write_text(payload, encoding="utf-8")
            await self.login()
            self.assertEqual((await self.api("clip")).status, 410)
        with self.file.open("wb") as file:
            file.truncate(ev.MAX_CLIP + 1)
        await self.login()
        self.assertEqual((await self.api("clip")).status, 410)

    async def test_linked_files_are_rejected(self):
        original = self.file.with_suffix(".data")
        self.file.rename(original)
        self.file.hardlink_to(original)
        await self.login()
        self.assertEqual((await self.api("clip")).status, 410)

    async def test_parallel_requests_receive_only_one_copy(self):
        await self.login()
        results = await asyncio.gather(self.api("clip"), self.api("clip"))
        self.assertEqual(sorted(r.status for r in results), [200, 403])

    async def test_channel_participant_and_region_boundaries(self):
        frame = self.data["frames"][0]
        marker, event = frame["markers"][0], frame["events"][0]
        for changes in ({"shape": 2}, {"shape": 6, "name": "ATAG-login"}, {"x": 6},
                        {"name": "/Evidence/#" + TOKEN}, {"angle": float("nan")}, {"id": "login"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                ev.validate_frames([frame | {"markers": [marker | changes], "inventory": {}}])
        for changes in ({"kind": 6}, {"kind": 10}, {"kind": 20}, {"kind": 22, "text": "создано администратором"},
                        {"kind": 47, "text": "OOC · сообщение"}, {"kind": 47, "text": "LOOC · сообщение"},
                        {"kind": 47, "text": "Чат мёртвых · сообщение"}, {"kind": 48, "actor": 99},
                        {"kind": 47, "actor": 99, "text": "Радио · сообщение"},
                        {"time": frame["at"] - 1000}, {"time": frame["at"] + 1}, {"endX": 5.2},
                        {"map": 2}, {"y": float("inf")}, {"target": "user"}, {"text": "/evidence/#" + TOKEN}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                ev.validate_frames([frame | {"events": [event | changes]}])
        for contents in ({"99": ["item"]}, {"7": ["/evidence/#" + TOKEN]}):
            with self.assertRaises(ValueError):
                ev.validate_frames([frame | {"inventory": contents}])
        for changes in ({"x": 2}, {"radius": 5}, {"at": frame["at"] + 1001}, {"events": [event]}):
            with self.assertRaises(ValueError):
                ev.validate_frames([frame, frame | {"at": frame["at"] + 100, "events": []} | changes])
        ev.validate_frames([frame | {"events": [event | {"kind": 47, "text": "Речь · Имя · Привет"}]},
                            frame | {"at": frame["at"] + 1, "events": []}])

    async def test_hidden_duplicate_keys_are_never_served(self):
        raw = json.dumps(self.data).replace('"text":', '"text": "forbidden", "text":')
        self.file.write_text(raw, encoding="utf-8")
        await self.login()
        response = await self.api("clip")
        self.assertEqual(response.status, 410)
        self.assertNotIn("forbidden", await response.text())

    async def test_unknown_nested_fields_and_oversized_selections_are_rejected(self):
        frame = self.data["frames"][0]
        for invalid in (frame | {"radius": 25}, frame | {"private": True},
                        frame | {"events": [frame["events"][0] | {"account": "private"}]},
                        frame | {"markers": [frame["markers"][0] | {"private": True}]},
                        frame | {"inventory": {"7": ["item"] * 301}}):
            self.file.write_text(json.dumps(self.data | {"frames": [invalid]}), encoding="utf-8")
            await self.login()
            self.assertEqual((await self.api("clip")).status, 410)


if __name__ == "__main__":
    unittest.main()
