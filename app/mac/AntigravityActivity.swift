import Foundation

enum AntigravityActivity {
    static func sessions(_ object: Any, now: Double) -> [String: [String: Any]]? {
        guard let root = object as? [String: Any],
              let summaries = root["trajectorySummaries"] as? [String: Any], summaries.count <= 2000 else { return nil }
        let iso = ISO8601DateFormatter()
        iso.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let plain = ISO8601DateFormatter()
        var result: [String: [String: Any]] = [:]
        for (id, value) in summaries {
            guard !id.isEmpty, id.count <= 256, let row = value as? [String: Any], let status = row["status"] as? String else { continue }
            let working = ["CASCADE_RUN_STATUS_RUNNING", "CASCADE_RUN_STATUS_BUSY", "CASCADE_RUN_STATUS_CANCELING"].contains(status)
            guard working || status == "CASCADE_RUN_STATUS_IDLE" else { continue }
            let modified = (row["lastModifiedTime"] as? String).flatMap { iso.date(from: $0) ?? plain.date(from: $0) }?.timeIntervalSince1970
            if !working, modified == nil || now - modified! > 600 || modified! > now + 8 { continue }
            result[id] = [
                "character": "gemini", "client": "antigravity", "pose": working ? "thinking" : "idle",
                "event": working ? "PreInvocation" : "Stop", "ts": working ? now : modified!,
            ]
        }
        return result
    }

    static func client(for state: [String: Any], sessions: [String: Any], fallback: String) -> String {
        if let client = state["client"] as? String, !client.isEmpty { return client }
        if let id = state["session"] as? String, let row = sessions[id] as? [String: Any],
           let client = row["client"] as? String, !client.isEmpty { return client }
        return fallback
    }

    static func merge(_ existing: [String: Any], desktop: [String: Any]) -> [String: Any] {
        var result = existing
        for (id, value) in desktop {
            guard let observation = value as? [String: Any] else { continue }
            if let prior = result[id] as? [String: Any] {
                if let client = prior["client"] as? String, client != "antigravity" {
                    result["antigravity-desktop:\(id)"] = observation
                    continue
                }
                // Match the existing hook/bridge tolerance and retain recent tool details.
                let priorTime = prior["ts"] as? Double ?? 0
                let observedTime = observation["ts"] as? Double ?? 0
                if priorTime >= observedTime - 2 { continue }
            }
            result[id] = observation
        }
        return result
    }

    static func state(_ sessions: [String: Any], now: Double, client: String? = "antigravity") -> [String: Any] {
        let active = sessions.values.compactMap { $0 as? [String: Any] }.filter {
            guard (client == nil || $0["client"] as? String == client), let pose = $0["pose"] as? String,
                  let ts = $0["ts"] as? Double, ts <= now + 8 else { return false }
            return !["idle", "sleeping", "tired", "happy", "proud", "bye"].contains(pose)
                && !["Stop", "SessionEnd"].contains($0["event"] as? String ?? "")
                && now - ts < (pose == "asking" ? 600 : 180)
        }
        let picked = active.sorted {
            let askingA = $0["pose"] as? String == "asking", askingB = $1["pose"] as? String == "asking"
            if askingA != askingB { return askingA }
            return ($0["ts"] as? Double ?? 0) > ($1["ts"] as? Double ?? 0)
        }.first
        let pose = picked?["pose"] as? String ?? "idle"
        return ["character": "gemini", "client": picked?["client"] as? String ?? client ?? "antigravity", "pose": pose,
                "event": picked?["event"] as? String ?? (picked == nil ? "Stop" : "PreInvocation"), "ts": now]
    }
}
