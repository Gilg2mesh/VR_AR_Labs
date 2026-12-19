#!/usr/bin/env python3
"""Real loopback HTTP tests; all stored sessions live in a temporary directory."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import http.client
import io
import json
from pathlib import Path
import socket
import tempfile
import threading
import time
import unittest

import lab5_server as api


class HttpTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="Lab5Tests-")
        self.data = Path(self.temp.name) / "sessions.jsonl"
        self.start_server()

    def start_server(self):
        self.server = api.Lab5Server(0, self.data)
        self.thread = threading.Thread(target=self.server.serve_forever, kwargs={"poll_interval": .02}, daemon=True)
        self.thread.start()

    def stop_server(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(2)

    def tearDown(self):
        self.stop_server()
        self.temp.cleanup()

    def call(self, method, path, payload=None, raw=None, content_type="application/json", timeout=2):
        connection = http.client.HTTPConnection("127.0.0.1", self.server.server_port, timeout=timeout)
        try:
            body = raw if raw is not None else (json.dumps(payload).encode() if payload is not None else None)
            connection.request(method, path, body=body, headers={"Content-Type": content_type})
            response = connection.getresponse()
            return response.status, response.read()
        finally:
            connection.close()

    def payload(self, **changes):
        data = {"sessionId": "test-session-01", "participantId": "Якимов", "durationSeconds": 42.5,
                "errors": 1, "ramCapacityGb": 32, "completedUtc": "2026-12-19T10:00:00Z"}
        return dict(data, **changes)

    def test_health_and_dynamic_sensors(self):
        status, raw = self.call("GET", "/health")
        self.assertEqual((status, json.loads(raw)), (200, {"service": "lab5", "status": "ok", "apiVersion": 1}))
        _, first = self.call("GET", "/api/sensors")
        time.sleep(.04)
        status, second = self.call("GET", "/api/sensors")
        a, b = json.loads(first), json.loads(second)
        self.assertEqual(status, 200)
        self.assertEqual(b["sequence"], a["sequence"] + 1)
        self.assertNotEqual(a["serverUtc"], b["serverUtc"])
        for key, low, high in [("temperatureC", 21.5, 26.5), ("humidityPercent", 37, 53), ("voltageV", 11.85, 12.15)]:
            self.assertIsInstance(b[key], (int, float))
            self.assertTrue(low <= b[key] <= high)

    def test_accept_idempotency_and_conflict(self):
        status, first = self.call("POST", "/api/sessions", self.payload())
        self.assertEqual(status, 201)
        receipt = json.loads(first)
        self.assertTrue(receipt["accepted"])
        self.assertEqual(receipt["sessionId"], "test-session-01")
        status, same = self.call("POST", "/api/sessions", self.payload(completedUtc="2026-12-19T10:00:00+00:00"))
        self.assertEqual((status, json.loads(same)), (200, receipt))
        self.assertEqual(self.call("POST", "/api/sessions", self.payload(errors=2))[0], 409)
        self.assertEqual(len(self.data.read_text(encoding="utf-8").splitlines()), 1)

    def test_receipt_survives_restart(self):
        _, before = self.call("POST", "/api/sessions", self.payload())
        self.stop_server()
        self.start_server()
        status, after = self.call("POST", "/api/sessions", self.payload())
        self.assertEqual((status, json.loads(after)), (200, json.loads(before)))
        record = json.loads(self.data.read_text(encoding="utf-8"))
        self.assertEqual(record["payload"]["participantId"], "Якимов")
        self.assertEqual(record["receipt"], json.loads(before))

    def test_simultaneous_retries_write_once(self):
        with ThreadPoolExecutor(max_workers=8) as pool:
            responses = list(pool.map(lambda _: self.call("POST", "/api/sessions", self.payload(), timeout=4), range(8)))
        self.assertEqual(sum(code == 201 for code, _ in responses), 1)
        self.assertEqual(sum(code == 200 for code, _ in responses), 7)
        self.assertEqual(len({json.loads(raw)["receiptId"] for _, raw in responses}), 1)
        self.assertEqual(len(self.data.read_text(encoding="utf-8").splitlines()), 1)

    def test_invalid_types_ranges_and_fields(self):
        invalid = [dict(durationSeconds=True), dict(durationSeconds=10**600), dict(durationSeconds=-1), dict(durationSeconds=86401),
                   dict(errors=True), dict(errors=1.0), dict(errors=-1), dict(ramCapacityGb=4), dict(participantId=" "),
                   dict(participantId="x" * 81), dict(participantId="bad\nname"), dict(participantId="\ud800"),
                   dict(sessionId="../bad"), dict(completedUtc="2026-12-19T10:00:00"), dict(completedUtc="invalid"),
                   dict(completedUtc="2026-12-19T10:00:00+02:00"), dict(extra=True)]
        for changes in invalid:
            with self.subTest(changes=repr(changes)[:100]):
                self.assertEqual(self.call("POST", "/api/sessions", self.payload(**changes))[0], 400)
        self.assertEqual(self.call("POST", "/api/sessions", [1, 2])[0], 400)
        missing = self.payload(); del missing["errors"]
        self.assertEqual(self.call("POST", "/api/sessions", missing)[0], 400)
        self.assertFalse(self.data.exists())

    def test_invalid_json_utf8_duplicates_and_size(self):
        for raw in [b'{"x":', b'\xff', b'{"x":1,"x":2}', b'NaN', b'Infinity', b'[' * 1500]:
            with self.subTest(raw=raw[:30]):
                self.assertEqual(self.call("POST", "/api/sessions", raw=raw)[0], 400)
        self.assertEqual(self.call("POST", "/api/sessions", raw=b'x' * (api.MAX_BODY + 1))[0], 413)
        self.assertEqual(self.call("POST", "/api/sessions", self.payload(), content_type="text/plain")[0], 415)
        self.assertFalse(self.data.exists())

    def test_explicit_negative_routes_and_not_found(self):
        status, raw = self.call("GET", "/test/sensors/malformed")
        self.assertEqual(status, 200)
        with self.assertRaises(json.JSONDecodeError): json.loads(raw)
        status, raw = self.call("GET", "/test/sensors/error")
        self.assertEqual((status, json.loads(raw)["error"]["code"]), (503, "test_unavailable"))
        self.assertEqual(self.call("GET", "/api/sensors?mode=error")[0], 400)
        self.assertEqual(self.call("GET", "/missing")[0], 404)
        self.assertEqual(self.call("POST", "/missing", self.payload())[0], 404)

    def test_slow_route_times_out_without_breaking_health(self):
        start = time.monotonic()
        with self.assertRaises((TimeoutError, socket.timeout)):
            self.call("GET", "/test/sensors/slow", timeout=.15)
        self.assertLess(time.monotonic() - start, 1.5)
        self.assertEqual(self.call("GET", "/health")[0], 200)

    def test_slow_route_returns_real_json_after_delay(self):
        start = time.monotonic()
        status, raw = self.call("GET", "/test/sensors/slow", timeout=7)
        self.assertGreaterEqual(time.monotonic() - start, api.SLOW_SECONDS - .1)
        self.assertEqual(status, 200)
        self.assertGreaterEqual(json.loads(raw)["sequence"], 1)

    def test_corrupt_storage_is_preserved_and_rejected(self):
        bad = Path(self.temp.name) / "corrupt.jsonl"
        bad.write_bytes(b'{not valid}\n')
        with self.assertRaisesRegex(ValueError, "original file was left unchanged"):
            api.SessionStore(bad)
        self.assertEqual(bad.read_bytes(), b'{not valid}\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--results", type=Path)
    args = parser.parse_args()
    output = io.StringIO()
    started = time.monotonic()
    result = unittest.TextTestRunner(stream=output, verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(HttpTests))
    print(output.getvalue())
    if args.results:
        args.results.parent.mkdir(parents=True, exist_ok=True)
        args.results.write_text(json.dumps({"utc": api.utc_now(), "passed": result.wasSuccessful(), "tests": result.testsRun,
            "failures": len(result.failures), "errors": len(result.errors), "durationSeconds": round(time.monotonic() - started, 3),
            "scope": "Real HTTP on 127.0.0.1, isolated temporary JSONL storage; no Unity/Meta input.", "details": output.getvalue()}, ensure_ascii=False, indent=2), encoding="utf-8")
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    raise SystemExit(main())
