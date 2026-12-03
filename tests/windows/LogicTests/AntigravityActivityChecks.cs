using System;
using System.Collections.Generic;
using System.Linq;
using CrossPet;

static class AntigravityActivityChecks
{
    static Dictionary<string, object> Row(params object[] pairs)
    {
        var row = new Dictionary<string, object>();
        for (int i = 0; i < pairs.Length; i += 2) row[(string)pairs[i]] = pairs[i + 1];
        return row;
    }

    static Dictionary<string, object> Session(Dictionary<string, object> sessions, string id)
    {
        return (Dictionary<string, object>)sessions[id];
    }

    public static void Run(Action<string, bool> check)
    {
        const double now = 1800000000;
        var routing = Row("same", Row("client", "antigravity"));
        check("Antigravity activity: legacy hook uses its session client", AntigravityActivity.ClientForState(Row("session", "same"), routing, "gemini") == "antigravity");
        check("Antigravity activity: legacy Gemini hook retains its fallback client", AntigravityActivity.ClientForState(Row(), routing, "gemini") == "gemini");
        check("Antigravity activity: explicit client takes precedence", AntigravityActivity.ClientForState(Row("client", "gemini", "session", "same"), routing, "other") == "gemini");
        var summaries = Row(
            "running", Row("status", "CASCADE_RUN_STATUS_RUNNING", "summary", "private title", "text", "private text"),
            "busy", Row("status", "CASCADE_RUN_STATUS_BUSY"),
            "canceling", Row("status", "CASCADE_RUN_STATUS_CANCELING"),
            "old", Row("status", "CASCADE_RUN_STATUS_IDLE", "lastModifiedTime", "2020-01-01T00:00:00Z"),
            "unknown", Row("status", "NEW_UNKNOWN_STATUS"),
            "bad", 1,
            "", Row("status", "CASCADE_RUN_STATUS_RUNNING"),
            new string('x', 257), Row("status", "CASCADE_RUN_STATUS_RUNNING"));
        var rows = AntigravityActivity.Sessions(Row("trajectorySummaries", summaries), now);
        check("Antigravity activity: running, busy, canceling preserve canonical IDs", rows.Count == 3
            && rows.ContainsKey("running") && rows.ContainsKey("busy") && rows.ContainsKey("canceling"));
        check("Antigravity activity: whitelist metadata without title or text", rows.Values.Cast<Dictionary<string, object>>()
            .All(r => r.Count == 5 && (string)r["client"] == "antigravity" && (string)r["pose"] == "thinking"
                && (string)r["character"] == "gemini" && (string)r["event"] == "PreInvocation" && (double)r["ts"] == now));
        check("Antigravity activity: invalid schema is distinct from empty result",
            AntigravityActivity.Sessions(Row("unexpected", Row()), now) == null
            && AntigravityActivity.Sessions(null, now) == null
            && AntigravityActivity.Sessions(Row("trajectorySummaries", Row()), now).Count == 0);
        var excessive = new Dictionary<string, object>();
        for (int i = 0; i < 2001; i++) excessive[i.ToString()] = Row();
        check("Antigravity activity: reject oversized response", AntigravityActivity.Sessions(Row("trajectorySummaries", excessive), now) == null);

        var epoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);
        string recent = epoch.AddSeconds(now - 10).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        string fractional = recent.Replace("Z", ".123456789Z");
        var idleRows = AntigravityActivity.Sessions(Row("trajectorySummaries", Row(
            "plain", Row("status", "CASCADE_RUN_STATUS_IDLE", "lastModifiedTime", recent),
            "fraction", Row("status", "CASCADE_RUN_STATUS_IDLE", "lastModifiedTime", fractional),
            "boundary", Row("status", "CASCADE_RUN_STATUS_IDLE", "lastModifiedTime", epoch.AddSeconds(now - 600).ToString("o")),
            "stale", Row("status", "CASCADE_RUN_STATUS_IDLE", "lastModifiedTime", epoch.AddSeconds(now - 601).ToString("o")),
            "future", Row("status", "CASCADE_RUN_STATUS_IDLE", "lastModifiedTime", epoch.AddSeconds(now + 9).ToString("o")),
            "missing", Row("status", "CASCADE_RUN_STATUS_IDLE"),
            "invalid", Row("status", "CASCADE_RUN_STATUS_IDLE", "lastModifiedTime", "invalid"))), now);
        check("Antigravity activity: plain/fractional ISO idle timestamps and stale filtering", idleRows.Count == 3
            && (string)Session(idleRows, "fraction")["event"] == "Stop"
            && Math.Abs((double)Session(idleRows, "fraction")["ts"] - (now - 10 + .1234567)) < .000001);

        var desktop = Row("same-conversation", Row("client", "antigravity", "pose", "thinking", "ts", now));
        var hook = Row("same-conversation", Row("client", "antigravity", "pose", "running", "commandName", "python3", "ts", now - 1));
        var merged = AntigravityActivity.Merge(hook, desktop);
        check("Antigravity activity: duplicate conversation retains recent native tool metadata", merged.Count == 1
            && (string)Session(merged, "same-conversation")["commandName"] == "python3"
            && (string)Session(hook, "same-conversation")["pose"] == "running");
        var grace = Row("same-conversation", Row("client", "antigravity", "pose", "running", "ts", now - 2));
        check("Antigravity activity: inclusive two-second merge grace", (string)Session(AntigravityActivity.Merge(grace, desktop), "same-conversation")["pose"] == "running");
        var old = Row("same-conversation", Row("client", "antigravity", "pose", "idle", "ts", now - 10));
        check("Antigravity activity: newer observation replaces stale native entry", (string)Session(AntigravityActivity.Merge(old, desktop), "same-conversation")["pose"] == "thinking");
        var other = Row("same-conversation", Row("client", "gemini", "pose", "writing", "ts", now));
        var separate = AntigravityActivity.Merge(other, desktop);
        check("Antigravity activity: colliding IDs from distinct clients stay independent", separate.Count == 2
            && (string)Session(separate, "same-conversation")["client"] == "gemini"
            && (string)Session(separate, "antigravity-desktop:same-conversation")["client"] == "antigravity");

        check("Antigravity activity: desktop work becomes thinking", (string)AntigravityActivity.State(rows, now)["pose"] == "thinking");
        var idle = AntigravityActivity.State(Row(), now);
        check("Antigravity activity: no activity becomes idle Stop", (string)idle["pose"] == "idle" && (string)idle["event"] == "Stop");
        var mixed = Row("desktop", Row("client", "antigravity", "pose", "idle", "event", "Stop", "ts", now),
            "cli", Row("client", "antigravity", "pose", "asking", "ts", now - 1),
            "other", Row("client", "gemini", "pose", "writing", "ts", now));
        check("Antigravity activity: asking wins arbitration and expires", (string)AntigravityActivity.State(mixed, now)["pose"] == "asking"
            && (string)AntigravityActivity.State(mixed, now + 601)["pose"] == "idle");
        var cliOnly = Row("cli", Row("client", "gemini", "pose", "writing", "event", "PreToolUse", "ts", now));
        check("Antigravity activity: client filtering and all-client arbitration", (string)AntigravityActivity.State(cliOnly, now)["pose"] == "idle"
            && (string)AntigravityActivity.State(cliOnly, now, null)["pose"] == "writing"
            && (string)AntigravityActivity.State(cliOnly, now, null)["client"] == "gemini");
        foreach (string evt in new[] { "Stop", "SessionEnd" })
            check("Antigravity activity: " + evt + " terminates even a working pose", (string)AntigravityActivity.State(
                Row("x", Row("client", "antigravity", "pose", "thinking", "event", evt, "ts", now)), now)["pose"] == "idle");
        foreach (string pose in new[] { "idle", "sleeping", "tired", "happy", "proud", "bye" })
            check("Antigravity activity: inactive pose " + pose, (string)AntigravityActivity.State(
                Row("x", Row("client", "antigravity", "pose", pose, "ts", now)), now)["pose"] == "idle");
        foreach (string pose in new[] { "thinking", "asking" })
        {
            double lifetime = pose == "asking" ? 600 : 180;
            check("Antigravity activity: " + pose + " lifetime boundary", (string)AntigravityActivity.State(
                Row("x", Row("client", "antigravity", "pose", pose, "ts", now - lifetime)), now)["pose"] == "idle"
                && (string)AntigravityActivity.State(Row("x", Row("client", "antigravity", "pose", pose, "ts", now - lifetime + 1)), now)["pose"] == pose);
        }
        check("Antigravity activity: reject future or nonnumeric timestamp", (string)AntigravityActivity.State(Row(
            "future", Row("client", "antigravity", "pose", "thinking", "ts", now + 9),
            "string", Row("client", "antigravity", "pose", "thinking", "ts", now.ToString())), now)["pose"] == "idle");
        check("Antigravity activity: JSON integer/decimal timestamps", (string)AntigravityActivity.State(Row(
            "integer", Row("client", "antigravity", "pose", "thinking", "ts", (int)now),
            "decimal", Row("client", "antigravity", "pose", "writing", "ts", (decimal)now + 1)), now)["pose"] == "writing");
    }
}
