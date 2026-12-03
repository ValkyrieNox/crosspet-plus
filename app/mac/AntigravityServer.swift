import Foundation

enum AntigravityServer {
    static func csrfToken(command: String, environment: String? = nil) -> String? {
        let arguments = command.split(whereSeparator: { $0.isWhitespace }).map(String.init)
        for (index, argument) in arguments.enumerated() {
            if argument.hasPrefix("--csrf_token=") {
                let token = String(argument.dropFirst("--csrf_token=".count))
                if !token.isEmpty { return token }
            }
            if argument == "--csrf_token", index + 1 < arguments.count {
                let token = arguments[index + 1]
                if !token.isEmpty, !token.hasPrefix("--") { return token }
            }
        }
        // Antigravity 2.37 passes its local CSRF token through the child environment.
        let prefix = "ANTIGRAVITY_SERVER_CSRF_TOKEN="
        for entry in (environment ?? "").split(whereSeparator: { $0.isWhitespace }) where entry.hasPrefix(prefix) {
            let token = String(entry.dropFirst(prefix.count))
            if !token.isEmpty { return token }
        }
        return nil
    }
}
