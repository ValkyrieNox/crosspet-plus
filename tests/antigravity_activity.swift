import Foundation

@main
struct AntigravityActivityTests {
    static func main() {
        let now = 1_800_000_000.0
        let payload: [String: Any] = ["trajectorySummaries": [
            "running": ["status": "CASCADE_RUN_STATUS_RUNNING", "summary": "private conversation title"],
            "busy": ["status": "CASCADE_RUN_STATUS_BUSY"],
            "canceling": ["status": "CASCADE_RUN_STATUS_CANCELING"],
            "old": ["status": "CASCADE_RUN_STATUS_IDLE", "lastModifiedTime": "2020-01-01T00:00:00Z"],
            "unknown": ["status": "NEW_UNKNOWN_STATUS"],
        ]]
        let rows = AntigravityActivity.sessions(payload, now: now)!
        assert(rows.count == 3)
        assert(rows["running"] != nil, "desktop and hook must use the same conversation identity")
        assert(rows.values.allSatisfy { $0["pose"] as? String == "thinking" && $0["client"] as? String == "antigravity" })
        assert(!String(describing: rows).contains("private conversation title"))
        assert(AntigravityActivity.sessions(["unexpected": [:]], now: now) == nil)
        assert(AntigravityActivity.sessions(["trajectorySummaries": [:]], now: now)!.isEmpty)

        let busy = AntigravityActivity.state(rows, now: now)
        assert(busy["pose"] as? String == "thinking")
        let idle = AntigravityActivity.state([:], now: now)
        assert(idle["pose"] as? String == "idle" && idle["event"] as? String == "Stop")
        let mixed: [String: Any] = [
            "desktop": ["client": "antigravity", "pose": "idle", "event": "Stop", "ts": now],
            "cli": ["client": "antigravity", "pose": "asking", "ts": now - 1],
            "other": ["client": "gemini", "pose": "writing", "ts": now],
        ]
        assert(AntigravityActivity.state(mixed, now: now)["pose"] as? String == "asking")
        assert(AntigravityActivity.state(mixed, now: now + 601)["pose"] as? String == "idle")
        let cliOnly: [String: Any] = ["cli": ["client": "gemini", "pose": "writing", "event": "PreToolUse", "ts": now]]
        assert(AntigravityActivity.state(cliOnly, now: now)["pose"] as? String == "idle")
        assert(AntigravityActivity.state(cliOnly, now: now, client: nil)["pose"] as? String == "writing")
        assert(AntigravityActivity.state(cliOnly, now: now, client: nil)["client"] as? String == "gemini")
        let desktop: [String: Any] = ["same-conversation": ["client": "antigravity", "pose": "thinking", "ts": now]]
        let hook: [String: Any] = ["same-conversation": ["client": "antigravity", "pose": "running", "commandName": "python3", "ts": now - 1]]
        assert(AntigravityActivity.client(for: ["session": "same-conversation"], sessions: hook, fallback: "gemini") == "antigravity")
        assert(AntigravityActivity.client(for: [:], sessions: hook, fallback: "gemini") == "gemini")
        assert(AntigravityActivity.client(for: ["client": "gemini", "session": "same-conversation"], sessions: hook, fallback: "other") == "gemini")
        let merged = AntigravityActivity.merge(hook, desktop: desktop)
        assert(merged.count == 1, "one conversation observed twice remains one task")
        assert((merged["same-conversation"] as? [String: Any])?["commandName"] as? String == "python3")
        let old: [String: Any] = ["same-conversation": ["client": "antigravity", "pose": "idle", "ts": now - 10]]
        assert((AntigravityActivity.merge(old, desktop: desktop)["same-conversation"] as? [String: Any])?["pose"] as? String == "thinking")
        let otherClient: [String: Any] = ["same-conversation": ["client": "gemini", "pose": "thinking", "ts": now]]
        assert(AntigravityActivity.merge(otherClient, desktop: desktop).count == 2, "independent clients keep independent sessions")
        print("PASS Antigravity desktop activity, stale data, independent clients and metadata-only projection")
    }
}
