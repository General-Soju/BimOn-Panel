# ============================================================
# [파일 역할] MCP stdio 도구 목록 진단 (모델·문서 도구 실행 없음)
# [핵심 함수] check — initialize와 tools/list만 호출
# [연결 문서] docs/USAGE.md #MCP-업데이트-확인
# [최종 동기화] 2026-11-08
# ============================================================
import argparse
import json
import subprocess
import threading
from queue import Queue, Empty


def check(executable, target):
    process = subprocess.Popen([executable, "--target", target], stdin=subprocess.PIPE,
                               stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                               text=True, encoding="utf-8", creationflags=subprocess.CREATE_NO_WINDOW)
    lines = Queue()
    def read():
        for line in process.stdout:
            lines.put(line)
    threading.Thread(target=read, daemon=True).start()
    def request(identifier, method, params):
        process.stdin.write(json.dumps({"jsonrpc": "2.0", "id": identifier, "method": method, "params": params}) + "\n")
        process.stdin.flush()
        import time
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            try:
                response = json.loads(lines.get(timeout=max(0.01, deadline - time.monotonic())))
            except json.JSONDecodeError:
                continue
            except Empty:
                break
            if response.get("id") == identifier:
                if "error" in response:
                    raise RuntimeError(str(response["error"]))
                return response["result"]
        raise TimeoutError(method)
    try:
        init = request(1, "initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                       "clientInfo": {"name": "BimOnPanel-check", "version": "1.1.0"}})
        process.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
        process.stdin.flush()
        listing = request(2, "tools/list", {})
        names = {t["name"] for t in listing["tools"]}
        expected = {"list_instances", "list_documents", "get_environment", "submit_job", "get_job", "cancel_job"}
        return {"target": target, "serverInfo": init.get("serverInfo"), "toolCount": len(names),
                "jobsSupported": expected.issubset(names), "missingJobTools": sorted(expected - names),
                "queryElements": "query_elements" in names}
    finally:
        process.terminate()
        try:
            process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("executable")
    args = parser.parse_args()
    print(json.dumps([check(args.executable, host) for host in ("revit", "autocad")], ensure_ascii=False, indent=2))
