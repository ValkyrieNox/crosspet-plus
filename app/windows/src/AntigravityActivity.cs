using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CrossPet
{
    // Pure projection shared by the desktop observer and native session arbitration.
    static class AntigravityActivity
    {
        public static Dictionary<string, object> Sessions(object value, double now)
        {
            var root = value as Dictionary<string, object>;
            var summaries = Get(root, "trajectorySummaries") as Dictionary<string, object>;
            if (summaries == null || summaries.Count > 2000) return null;
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var entry in summaries)
            {
                var row = entry.Value as Dictionary<string, object>;
                var status = Get(row, "status") as string;
                if (entry.Key.Length == 0 || entry.Key.Length > 256 || status == null) continue;
                bool working = status == "CASCADE_RUN_STATUS_RUNNING" || status == "CASCADE_RUN_STATUS_BUSY"
                    || status == "CASCADE_RUN_STATUS_CANCELING";
                if (!working && status != "CASCADE_RUN_STATUS_IDLE") continue;
                double modified = 0;
                if (!working && (!ModifiedTime(Get(row, "lastModifiedTime") as string, out modified)
                    || now - modified > 600 || modified > now + 8)) continue;
                // Deliberately whitelist metadata: summaries and conversation text never leave this projection.
                result[entry.Key] = new Dictionary<string, object> {
                    { "character", "gemini" }, { "client", "antigravity" },
                    { "pose", working ? "thinking" : "idle" }, { "event", working ? "PreInvocation" : "Stop" },
                    { "ts", working ? now : modified }
                };
            }
            return result;
        }

        public static string ClientForState(Dictionary<string, object> state, Dictionary<string, object> sessions, string fallback)
        {
            var client = Get(state, "client") as string;
            if (!string.IsNullOrEmpty(client)) return client;
            var id = Get(state, "session") as string;
            var row = id == null ? null : Get(sessions, id) as Dictionary<string, object>;
            client = Get(row, "client") as string;
            return string.IsNullOrEmpty(client) ? fallback : client;
        }

        public static Dictionary<string, object> Merge(Dictionary<string, object> existing, Dictionary<string, object> desktop)
        {
            var result = new Dictionary<string, object>(existing, StringComparer.Ordinal);
            foreach (var entry in desktop)
            {
                var observation = entry.Value as Dictionary<string, object>;
                if (observation == null) continue;
                var prior = Get(result, entry.Key) as Dictionary<string, object>;
                if (prior != null)
                {
                    var client = Get(prior, "client") as string;
                    if (client != null && client != "antigravity")
                    {
                        result["antigravity-desktop:" + entry.Key] = observation;
                        continue;
                    }
                    double priorTime, observedTime;
                    if (!Number(Get(prior, "ts"), out priorTime)) priorTime = 0;
                    if (!Number(Get(observation, "ts"), out observedTime)) observedTime = 0;
                    if (priorTime >= observedTime - 2) continue;
                }
                result[entry.Key] = observation;
            }
            return result;
        }

        public static Dictionary<string, object> State(Dictionary<string, object> sessions, double now, string client = "antigravity")
        {
            Dictionary<string, object> picked = null;
            double pickedTime = 0;
            foreach (var value in sessions.Values)
            {
                var row = value as Dictionary<string, object>;
                if (row == null || (client != null && Get(row, "client") as string != client)) continue;
                var pose = Get(row, "pose") as string;
                var evt = Get(row, "event") as string;
                double ts;
                if (pose == null || !Number(Get(row, "ts"), out ts) || !(ts <= now + 8)) continue;
                if (pose == "idle" || pose == "sleeping" || pose == "tired" || pose == "happy"
                    || pose == "proud" || pose == "bye" || evt == "Stop" || evt == "SessionEnd") continue;
                if (!(now - ts < (pose == "asking" ? 600 : 180))) continue;
                bool asking = pose == "asking";
                bool pickedAsking = Get(picked, "pose") as string == "asking";
                if (picked == null || (asking && !pickedAsking) || (asking == pickedAsking && ts > pickedTime))
                {
                    picked = row;
                    pickedTime = ts;
                }
            }
            return new Dictionary<string, object> {
                { "character", "gemini" }, { "client", Get(picked, "client") as string ?? client ?? "antigravity" },
                { "pose", Get(picked, "pose") as string ?? "idle" },
                { "event", Get(picked, "event") as string ?? (picked == null ? "Stop" : "PreInvocation") }, { "ts", now }
            };
        }

        static object Get(Dictionary<string, object> row, string key)
        {
            object value;
            return row != null && row.TryGetValue(key, out value) ? value : null;
        }

        static bool Number(object value, out double number)
        {
            number = 0;
            if (!(value is double || value is float || value is decimal || value is long || value is int
                || value is short || value is byte || value is uint || value is ulong || value is ushort || value is sbyte)) return false;
            number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return !double.IsNaN(number) && !double.IsInfinity(number);
        }

        static bool ModifiedTime(string text, out double seconds)
        {
            seconds = 0;
            if (text == null) return false;
            var match = Regex.Match(text, @"\A(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d+))?(Z|[+-]\d{2}:\d{2})\z");
            if (!match.Success) return false;
            var fraction = match.Groups[2].Value;
            if (fraction.Length > 7) fraction = fraction.Substring(0, 7);
            var normalized = match.Groups[1].Value + (fraction.Length == 0 ? "" : "." + fraction) + match.Groups[3].Value;
            DateTimeOffset parsed;
            if (!DateTimeOffset.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out parsed)) return false;
            seconds = (parsed - new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds;
            return true;
        }
    }
}
