import Cocoa

extension App {
    /// The desktop app no longer emits the legacy CLI hooks. Observe its local status RPC.
    func pollAntigravityActivity() {
        guard ready, !pauseRealEvents, !agyActivityInFlight, Date().timeIntervalSince(agyActivityAt) >= 2 else { return }
        agyActivityAt = Date()
        guard NSRunningApplication.runningApplications(withBundleIdentifier: "com.google.antigravity").contains(where: { !$0.isTerminated }) else {
            clearAntigravityActivity()
            return
        }
        agyActivityInFlight = true
        let session = agyActivitySession
        let cached = agyActivityPort
        DispatchQueue.global(qos: .utility).async { [weak self] in
            guard let self else { return }
            guard let (pid, token, port, _) = self.antigravityServer() else { self.finishAntigravityActivity(nil, pid: nil); return }
            let ports = port.map { [$0] } ?? cached.flatMap { $0.pid == pid ? [$0.port] : nil } ?? self.listeningPorts(pid)
            self.askAntigravityActivity(pid: pid, token: token, ports: ports, session: session)
        }
    }

    private func askAntigravityActivity(pid: Int32, token: String, ports: [Int], session: URLSession) {
        guard let port = ports.first else { finishAntigravityActivity(nil, pid: pid); return }
        let endpoint = "https://127.0.0.1:\(port)/exa.language_server_pb.LanguageServerService/GetAllCascadeTrajectories"
        var request = URLRequest(url: URL(string: endpoint)!)
        request.httpMethod = "POST"
        request.httpBody = Data("{}".utf8)
        request.timeoutInterval = 2
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue(token, forHTTPHeaderField: "X-Codeium-Csrf-Token")
        session.dataTask(with: request) { [weak self] data, response, _ in
            guard let self else { return }
            guard (response as? HTTPURLResponse)?.statusCode == 200, let data, data.count <= 8_000_000,
                  let object = try? JSONSerialization.jsonObject(with: data),
                  let rows = AntigravityActivity.sessions(object, now: Date().timeIntervalSince1970) else {
                self.askAntigravityActivity(pid: pid, token: token, ports: Array(ports.dropFirst()), session: session)
                return
            }
            self.finishAntigravityActivity(rows, pid: pid, port: port)
        }.resume()
    }

    private func finishAntigravityActivity(_ rows: [String: [String: Any]]?, pid: Int32?, port: Int? = nil) {
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.agyActivityInFlight = false
            guard self.ready, !self.pauseRealEvents else { return }
            guard let rows, let pid, let port else {
                self.agyActivityPort = nil
                self.clearAntigravityActivity()
                return
            }
            guard NSRunningApplication.runningApplications(withBundleIdentifier: "com.google.antigravity").contains(where: { !$0.isTerminated }), kill(pid, 0) == 0 else {
                self.clearAntigravityActivity()
                return
            }
            let source = "antigravity-desktop:\(pid)"
            if self.agyActivitySource != source { self.clearAntigravityActivity() }
            self.agyActivitySource = source
            self.agyActivityPort = (pid, port)
            self.agyDesktopSessions = rows
            let merged = self.mergedClawdSessions("gemini", ClawdSnapshot.json(self.nativeSessions("gemini")))
            self.js("setSessions('gemini', \(merged))")
            self.noteSessions("gemini", merged)
            let map = merged.data(using: .utf8).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] } ?? [:]
            var state = AntigravityActivity.state(map, now: Date().timeIntervalSince1970)
            // Use the existing instance-scoped cleanup so one observer cannot clear another's state.
            state["_crosspetPlus"] = source
            let signature = state["pose"] as? String == "idle" ? "idle" : ClawdSnapshot.json(state)
            guard signature != self.agyActivitySignature else { return }
            self.agyActivitySignature = signature
            let stamp = Date(), text = ClawdSnapshot.json(state)
            var characterSessions = map
            if var native = self.nativeClawdState("gemini") {
                native["client"] = AntigravityActivity.client(for: native, sessions: self.nativeSessions("gemini"), fallback: "gemini")
                characterSessions["native-character"] = native
            }
            let characterState = AntigravityActivity.state(characterSessions, now: stamp.timeIntervalSince1970, client: nil)
            self.lastPose["gemini"] = (characterState["pose"] as? String ?? "idle", stamp)
            self.clientStateSeen.insert("gemini")
            self.clientStates["gemini@antigravity"] = (text, stamp)
            if characterState["client"] as? String == "antigravity" || characterState["pose"] as? String == "idle" {
                self.js("applyCharState('gemini', \(text))")
            }
            if self.companionsForwarding {
                self.js("applyClientState('gemini', 'antigravity', \(text))")
                for pet in self.companions.values where pet.key == "gemini@antigravity" { pet.applyState(text, at: stamp) }
            }
            if state["pose"] as? String != "idle" { self.followEvent("gemini") }
        }
    }

    private func clearAntigravityActivity() {
        guard let source = agyActivitySource else { return }
        agyActivitySource = nil
        agyActivitySignature = ""
        agyDesktopSessions = [:]
        if let text = clientStates["gemini@antigravity"]?.text,
           let data = text.data(using: .utf8), let state = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
           state["_crosspetPlus"] as? String == source { clientStates.removeValue(forKey: "gemini@antigravity") }
        let keep = clientStates.keys.contains { $0.hasPrefix("gemini@") }
        if !keep { clientStateSeen.remove("gemini") }
        let clear = "clearClawdState('gemini', 'antigravity', \(quote(source)), \(keep))"
        js(clear)
        for pet in companions.values where pet.character == "gemini" { pet.js(clear) }
        let merged = mergedClawdSessions("gemini", ClawdSnapshot.json(nativeSessions("gemini")))
        js("setSessions('gemini', \(merged))")
        noteSessions("gemini", merged)
        stamps.removeValue(forKey: "gemini-state")
        clawdPresentation.resetPlayback()
        clawdSessionSignature = ""
    }
}
