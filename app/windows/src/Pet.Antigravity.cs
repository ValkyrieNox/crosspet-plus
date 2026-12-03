using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CrossPet
{
    sealed partial class Pet
    {
        DateTime agyActivityAt = DateTime.MinValue;
        bool agyActivityInFlight;
        string agyActivitySource, agyActivitySignature;
        Dictionary<string, object> agyDesktopSessions = new Dictionary<string, object>();

        // Desktop Antigravity can omit CLI hook events. Observe its local status RPC.
        async void PollAntigravityActivity()
        {
            if (!ready || Paused || agyActivityInFlight || (DateTime.UtcNow - agyActivityAt).TotalSeconds < 2) return;
            agyActivityAt = DateTime.UtcNow;
            agyActivityInFlight = true;
            try
            {
                var observation = await Task.Run(AntigravityQuota.ReadActivity);
                if (!ready || Paused || clawdStopping) return;
                if (!observation.HasValue) { ClearAntigravityActivity(); return; }
                var source = "antigravity-desktop:" + observation.Value.pid;
                if (agyActivitySource != source) ClearAntigravityActivity();
                agyActivitySource = source;
                agyDesktopSessions = observation.Value.sessions;
                var merged = MergeClawdSessions("gemini", Store.ReadJson(System.IO.Path.Combine(Store.State, "gemini-sessions.json")));
                var sessionsJson = Store.Json.Serialize(merged);
                Js($"setSessions('gemini', {sessionsJson})");
                NoteSessions("gemini", sessionsJson);
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
                var state = AntigravityActivity.State(merged, now);
                state["_crosspetPlus"] = source;
                var pose = state["pose"] as string;
                var signature = pose == "idle" ? "idle" : Store.Json.Serialize(state);
                if (signature == agyActivitySignature) return;
                agyActivitySignature = signature;
                var json = Store.Json.Serialize(state);
                var characterSessions = new Dictionary<string, object>(merged);
                var native = Store.ReadJson(System.IO.Path.Combine(Store.State, "gemini-state.json"));
                if (native != null)
                {
                    native["client"] = AntigravityActivity.ClientForState(native, Store.ReadJson(System.IO.Path.Combine(Store.State, "gemini-sessions.json")), "gemini");
                    characterSessions["native-character"] = native;
                }
                var characterState = AntigravityActivity.State(characterSessions, now, null);
                lastPose["gemini"] = (characterState["pose"] as string ?? "idle", DateTime.UtcNow);
                clientStateSeen.Add("gemini");
                clientStates["gemini@antigravity"] = (json, pose, DateTime.UtcNow);
                if (characterState["client"] as string == "antigravity" || characterState["pose"] as string == "idle")
                    Js($"applyCharState('gemini', {json})");
                if (CompanionsForwarding)
                {
                    Js($"applyClientState('gemini', 'antigravity', {json})");
                    foreach (var pet in companions.Values.Where(c => c.Key == "gemini@antigravity")) pet.ApplyState(json, pose);
                }
                if (pose != "idle") _ = FollowEvent("gemini");
            }
            catch (Exception e) { Store.Log("Antigravity 桌面状态读取失败: " + e.GetType().Name); ClearAntigravityActivity(); }
            finally { agyActivityInFlight = false; }
        }

        void ClearAntigravityActivity()
        {
            if (agyActivitySource == null) return;
            var source = agyActivitySource;
            agyActivitySource = null;
            agyActivitySignature = null;
            agyDesktopSessions.Clear();
            if (clientStates.TryGetValue("gemini@antigravity", out var prior)
                && Store.Json.DeserializeObject(prior.json) is Dictionary<string, object> state
                && state.TryGetValue("_crosspetPlus", out var owner) && owner as string == source)
                clientStates.Remove("gemini@antigravity");
            var keep = clientStates.Keys.Any(k => k.StartsWith("gemini@", StringComparison.Ordinal));
            if (!keep) clientStateSeen.Remove("gemini");
            var clear = $"clearClawdState('gemini', 'antigravity', {Q(source)}, {(keep ? "true" : "false")})";
            Js(clear);
            foreach (var pet in companions.Values.Where(c => c.Character == "gemini")) pet.Js(clear);
            PushClawdSessions(new[] { "gemini" });
            stamps.Remove("gemini-state");
            clawdPlayed.Clear();
            clawdRevision = null;
        }
    }
}
