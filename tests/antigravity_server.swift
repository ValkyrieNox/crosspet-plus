import Foundation

@main
struct AntigravityServerTests {
    static func main() {
        assert(AntigravityServer.csrfToken(command: "language_server --csrf_token old-token") == "old-token")
        assert(AntigravityServer.csrfToken(command: "language_server --csrf_token=old-token") == "old-token")
        assert(AntigravityServer.csrfToken(command: "language_server --standalone",
            environment: "language_server --standalone PATH=/usr/bin ANTIGRAVITY_SERVER_CSRF_TOKEN=new-token HOME=/Users/test") == "new-token")
        assert(AntigravityServer.csrfToken(command: "language_server --csrf_token old-token",
            environment: "ANTIGRAVITY_SERVER_CSRF_TOKEN=new-token") == "old-token")
        assert(AntigravityServer.csrfToken(command: "language_server --standalone") == nil)
        assert(AntigravityServer.csrfToken(command: "language_server",
            environment: "OTHER_ANTIGRAVITY_SERVER_CSRF_TOKEN=wrong ANTIGRAVITY_SERVER_CSRF_TOKEN=") == nil)
        assert(AntigravityServer.csrfToken(command: "language_server --csrf_token --standalone") == nil)
        print("PASS Antigravity CSRF discovery supports legacy arguments and current process environment")
    }
}
