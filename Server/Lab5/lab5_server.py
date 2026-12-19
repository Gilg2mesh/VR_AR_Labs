#!/usr/bin/env python3
"""Lab 5 loopback REST fixture. Python 3.9+, standard library only."""
import argparse
import datetime as dt
import json
import math
import os
from pathlib import Path
import re
import sys
import threading
import time
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlsplit

MAX_BODY = 16 * 1024
SLOW_SECONDS = 5
FIELDS = {"sessionId", "participantId", "durationSeconds", "errors", "ramCapacityGb", "completedUtc"}


def utc_now():
    return dt.datetime.now(dt.timezone.utc).isoformat(timespec="milliseconds").replace("+00:00", "Z")


def reject_constant(value):
    raise ValueError("Non-finite JSON number: " + value)


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Duplicate JSON field: " + key)
        result[key] = value
    return result


def parse_json(raw):
    return json.loads(raw, parse_constant=reject_constant, object_pairs_hook=unique_object)


def validate(payload):
    if not isinstance(payload, dict) or set(payload) != FIELDS:
        raise ValueError("Expected exactly: " + ", ".join(sorted(FIELDS)))
    session_id = payload["sessionId"]
    if not isinstance(session_id, str) or not re.fullmatch(r"[A-Za-z0-9_-]{1,128}", session_id):
        raise ValueError("sessionId must contain 1..128 ASCII letters, digits, '_' or '-'.")
    participant = payload["participantId"]
    if not isinstance(participant, str) or not 1 <= len(participant) <= 80 or not participant.strip():
        raise ValueError("participantId must contain 1..80 nonblank characters.")
    if any(ord(c) < 32 or 127 <= ord(c) <= 159 or 0xD800 <= ord(c) <= 0xDFFF for c in participant):
        raise ValueError("participantId cannot contain control characters.")
    duration = payload["durationSeconds"]
    if type(duration) not in (int, float) or not 0 <= duration <= 86400 or not math.isfinite(duration):
        raise ValueError("durationSeconds must be a finite number in 0..86400.")
    errors = payload["errors"]
    if type(errors) is not int or not 0 <= errors <= 1000000:
        raise ValueError("errors must be an integer in 0..1000000.")
    capacity = payload["ramCapacityGb"]
    if type(capacity) is not int or capacity not in (8, 16, 32, 64):
        raise ValueError("ramCapacityGb must be 8, 16, 32 or 64.")
    completed = payload["completedUtc"]
    if not isinstance(completed, str) or len(completed) > 40:
        raise ValueError("completedUtc must be an ISO 8601 UTC timestamp.")
    try:
        parsed = dt.datetime.fromisoformat(completed.replace("Z", "+00:00"))
    except ValueError as exc:
        raise ValueError("completedUtc must be an ISO 8601 UTC timestamp.") from exc
    if parsed.tzinfo is None or parsed.utcoffset() != dt.timedelta(0):
        raise ValueError("completedUtc must include UTC Z or +00:00.")
    return dict(payload, durationSeconds=float(duration), completedUtc=parsed.isoformat().replace("+00:00", "Z"))


class SessionStore:
    def __init__(self, path):
        self.path = Path(path).resolve()
        self.lock = threading.Lock()
        self.records = {}
        if self.path.exists():
            for line_number, line in enumerate(self.path.read_text(encoding="utf-8").splitlines(), 1):
                try:
                    record = parse_json(line)
                    payload = validate(record["payload"])
                    receipt = record["receipt"]
                    if not isinstance(receipt, dict) or receipt.get("accepted") is not True or receipt.get("sessionId") != payload["sessionId"]:
                        raise ValueError("Invalid receipt")
                    uuid.UUID(receipt["receiptId"])
                    if not isinstance(receipt["receivedUtc"], str):
                        raise ValueError("Invalid receivedUtc")
                    if payload["sessionId"] in self.records:
                        raise ValueError("Duplicate stored sessionId")
                    self.records[payload["sessionId"]] = (payload, receipt)
                except (ValueError, TypeError, KeyError) as exc:
                    raise ValueError(f"Invalid storage record at {self.path}:{line_number}; original file was left unchanged.") from exc

    def accept(self, payload):
        with self.lock:
            existing = self.records.get(payload["sessionId"])
            if existing is not None:
                return (200, existing[1]) if existing[0] == payload else (409, None)
            receipt = {"accepted": True, "receiptId": str(uuid.uuid4()), "sessionId": payload["sessionId"], "receivedUtc": utc_now()}
            record = json.dumps({"payload": payload, "receipt": receipt}, ensure_ascii=False, allow_nan=False, separators=(",", ":")) + "\n"
            self.path.parent.mkdir(parents=True, exist_ok=True)
            with self.path.open("a", encoding="utf-8", newline="\n") as stream:
                stream.write(record)
                stream.flush()
                os.fsync(stream.fileno())
            self.records[payload["sessionId"]] = (payload, receipt)
            return 201, receipt


class Lab5Server(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = False

    def __init__(self, port, store_path):
        self.store = SessionStore(store_path)
        self.sensor_lock = threading.Lock()
        self.sequence = 0
        super().__init__(("127.0.0.1", port), Handler)

    def sensors(self):
        with self.sensor_lock:
            self.sequence += 1
            sequence = self.sequence
        phase = time.monotonic()
        return {"temperatureC": round(24 + 2.5 * math.sin(phase / 13), 2),
                "humidityPercent": round(45 + 8 * math.sin(phase / 17), 2),
                "voltageV": round(12 + .15 * math.sin(phase / 7), 3),
                "serverUtc": utc_now(), "sequence": sequence}


class Handler(BaseHTTPRequestHandler):
    server_version = "Lab5LocalMock/1.0"
    protocol_version = "HTTP/1.1"
    timeout = 10

    def log_message(self, fmt, *args):
        # Never include request payloads, participant names or session IDs in access logs.
        print(utc_now(), self.client_address[0], fmt % args, flush=True)

    def send_body(self, status, raw, content_type="application/json; charset=utf-8"):
        self.close_connection = True
        try:
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(raw)))
            self.send_header("Cache-Control", "no-store")
            self.send_header("Connection", "close")
            self.end_headers()
            self.wfile.write(raw)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass  # Expected if a client times out against /test/sensors/slow.

    def send_json(self, status, data):
        self.send_body(status, json.dumps(data, ensure_ascii=False, allow_nan=False).encode("utf-8"))

    def fail(self, status, code, message):
        self.send_json(status, {"error": {"code": code, "message": message}})

    def do_GET(self):
        path = urlsplit(self.path)
        if path.query:
            return self.fail(400, "unexpected_query", "This API does not accept query parameters.")
        if path.path == "/health":
            return self.send_json(200, {"service": "lab5", "status": "ok", "apiVersion": 1})
        if path.path == "/api/sensors":
            return self.send_json(200, self.server.sensors())
        if path.path == "/test/sensors/malformed":
            return self.send_body(200, b'{"temperatureC":')
        if path.path == "/test/sensors/error":
            return self.fail(503, "test_unavailable", "Intentional local test failure.")
        if path.path == "/test/sensors/slow":
            time.sleep(SLOW_SECONDS)
            return self.send_json(200, self.server.sensors())
        return self.fail(404, "not_found", "Unknown endpoint.")

    def do_POST(self):
        if self.path != "/api/sessions":
            return self.fail(404, "not_found", "Unknown endpoint.")
        if self.headers.get_content_type() != "application/json":
            return self.fail(415, "content_type", "Content-Type must be application/json.")
        if self.headers.get("Transfer-Encoding"):
            return self.fail(400, "transfer_encoding", "Use a fixed Content-Length.")
        lengths = self.headers.get_all("Content-Length", [])
        if len(lengths) != 1 or not re.fullmatch(r"[0-9]+", lengths[0]):
            return self.fail(411, "content_length", "A single numeric Content-Length is required.")
        if len(lengths[0]) > 10:
            return self.fail(413, "body_too_large", "Maximum request body is 16384 bytes.")
        length = int(lengths[0])
        if length > MAX_BODY:
            return self.fail(413, "body_too_large", "Maximum request body is 16384 bytes.")
        try:
            raw = self.rfile.read(length)
            if len(raw) != length:
                return self.fail(400, "incomplete_body", "Request body was incomplete.")
            payload = validate(parse_json(raw.decode("utf-8")))
        except (ValueError, UnicodeDecodeError, RecursionError) as exc:
            return self.fail(400, "invalid_payload", str(exc))
        except TimeoutError:
            return self.fail(408, "request_timeout", "Request body timed out.")
        try:
            status, receipt = self.server.store.accept(payload)
        except OSError:
            return self.fail(500, "storage_error", "Session could not be saved. Retry with the same sessionId.")
        if status == 409:
            return self.fail(409, "session_conflict", "sessionId already has a different payload.")
        self.send_json(status, receipt)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--data-file", type=Path, default=Path(__file__).resolve().parent / "data" / "sessions.jsonl")
    parser.add_argument("--log-file", type=Path, help="Write process output directly to this file for hidden/background launches.")
    args = parser.parse_args()
    if not 0 <= args.port <= 65535:
        parser.error("--port must be in 0..65535 (0 selects a test port).")
    if args.log_file:
        args.log_file.parent.mkdir(parents=True, exist_ok=True)
        log_stream = args.log_file.open("a", encoding="utf-8", buffering=1)
        previous_stdout, previous_stderr = sys.stdout, sys.stderr
        sys.stdout = log_stream
        sys.stderr = log_stream
        sys.__stdout__ = log_stream
        sys.__stderr__ = log_stream
        for previous in (previous_stdout, previous_stderr):
            if previous is not None and not previous.closed:
                previous.close()
    server = Lab5Server(args.port, args.data_file)
    print(json.dumps({"service": "lab5", "url": f"http://127.0.0.1:{server.server_port}", "dataFile": str(server.store.path)}), flush=True)
    try:
        server.serve_forever(poll_interval=.1)
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
