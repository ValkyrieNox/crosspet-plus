using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace CrossPet
{
    /// <summary>
    /// Gemini 额度（可选，默认关）：和 macOS 版一样，向本机正在运行的 Antigravity 后台服务（language_server）问一次额度——
    /// 2.34 起优先读 %USERPROFILE%\.gemini\antigravity\daemon\hub_&lt;端口&gt;.json。
    /// 旧版兼容启动参数和进程环境。额度和桌面活动使用同一个本机服务。
    /// 只在内存里用，只发给 127.0.0.1；只信任本机的自签名证书。Antigravity 没开就不显示。
    /// </summary>
    static partial class AntigravityQuota
    {
        static readonly HttpClient http = new HttpClient(new HttpClientHandler
        {
            // 只信任本机 127.0.0.1 的自签名证书（Antigravity 后台服务用的是自签名 HTTPS）
            ServerCertificateCustomValidationCallback = (req, cert, chain, errors) => req.RequestUri.Host == "127.0.0.1",
        }) { Timeout = TimeSpan.FromSeconds(5) };
        static readonly object cacheLock = new object();
        static int cachedPid, cachedPort;
        static (int pid, string token, int? port)? activityServer;

        static List<int> Ports(int pid, int? port)
        {
            if (port is int knownPort) return new List<int> { knownPort };
            lock (cacheLock)
                if (cachedPid == pid && cachedPort > 0) return new List<int> { cachedPort };
            return ListeningPorts(pid);
        }

        static void CachePort(int pid, int port)
        {
            lock (cacheLock) { cachedPid = pid; cachedPort = port; }
        }
        /// <summary>最近一次找服务的结果（反馈「额度不对」用）</summary>
        public static string LastNote = "还没查过";

        public static async Task<(Dictionary<string, object> quota, bool usedCli)> Read(bool allowCli = true, bool keepCliNote = false)
        {
            var hub = FindHub(includeCli: true);
            var server = hub ?? FindServer();
            if (server != null)
            {
                var (pid, token, port) = server.Value;
                var ports = Ports(pid, port);
                LastNote = $"{DateTime.Now:MM-dd HH:mm} 找到服务进程（令牌来自{(hub != null ? "daemon 文件" : "启动参数或进程环境")}），端口 {ports.Count} 个";
                // 每个端口先问「额度汇总」（和 Antigravity 的「View Usage」同一份数据，刚对话完就更新），旧版没有这个接口时退回「用户状态」
                // （里面的额度是缓存，会慢几分钟；2026-10-14 实测 View Usage 已经 98%，用户状态里还是 100%）。和 macOS 版 askAntigravity 一致
                foreach (var candidatePort in ports)
                foreach (var method in new[] { "RetrieveUserQuotaSummary", "GetUserStatus" })
                {
                    try
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://127.0.0.1:{candidatePort}/exa.language_server_pb.LanguageServerService/{method}")
                        {
                            Content = new StringContent("{\"metadata\":{\"ideName\":\"antigravity\",\"extensionName\":\"antigravity\",\"locale\":\"en\"}}", Encoding.UTF8, "application/json"),
                        };
                        req.Headers.Add("X-Codeium-Csrf-Token", token);
                        using var res = await http.SendAsync(req);
                        if (res.StatusCode != HttpStatusCode.OK) continue;
                        var q = Parse(Store.Json.DeserializeObject(await res.Content.ReadAsStringAsync()));
                        if (q == null) continue;
                        CachePort(pid, candidatePort);
                        return (q, false);
                    }
                    catch { }
                }
                CachePort(0, 0);
            }
            if (!allowCli)
            {
                if (server == null && !keepCliNote) LastNote = $"{DateTime.Now:MM-dd HH:mm} 没找到 Antigravity 的服务进程（daemon\\hub_*.json、启动参数和进程环境均未提供令牌）";
                return (null, false);
            }
            var bin = FindCliBinary();
            if (bin != null)
            {
                var (q, err, ms) = await QueryCli(bin);
                if (err != null && err.StartsWith("起不来")) ForgetCli();
                if (q != null) { LastNote = $"{DateTime.Now:MM-dd HH:mm} （agy 命令行，{ms / 1000.0:0.0} 秒）"; return (q, true); }
                var w = await QueryWslCli();
                if (w.quota != null) { LastNote = $"{DateTime.Now:MM-dd HH:mm} （agy 命令行（{wslCliNote}），{w.ms / 1000.0:0.0} 秒）"; return (w.quota, true); }
                LastNote = $"{DateTime.Now:MM-dd HH:mm} agy 命令行失败：{err ?? w.error ?? "原因不明"}";
                return (null, true);
            }
            var wslRes = await QueryWslCli();
            if (wslRes.quota != null) { LastNote = $"{DateTime.Now:MM-dd HH:mm} （agy 命令行（{wslCliNote}），{wslRes.ms / 1000.0:0.0} 秒）"; return (wslRes.quota, true); }
            if (wslRes.error != null)
            {
                LastNote = $"{DateTime.Now:MM-dd HH:mm} agy 命令行失败（{wslCliNote}）：{wslRes.error}";
                return (null, true);
            }
            if (server == null) LastNote = $"{DateTime.Now:MM-dd HH:mm} 没找到 Antigravity 的服务进程（daemon\\hub_*.json、启动参数和进程环境均未提供令牌，也没找到 agy 命令）";
            return (null, false);
        }

        internal static async Task<(int pid, Dictionary<string, object> sessions)?> ReadActivity()
        {
            (int pid, string token, int? port)? server;
            lock (cacheLock) server = activityServer;
            if (server.HasValue)
            {
                try { using (var process = Process.GetProcessById(server.Value.pid)) { if (process.HasExited) server = null; } }
                catch { server = null; }
            }
            if (!server.HasValue) server = FindHub() ?? FindServer();
            lock (cacheLock) activityServer = server;
            if (!server.HasValue) return null;
            var (pid, token, port) = server.Value;
            foreach (var candidatePort in Ports(pid, port))
            {
                try
                {
                    using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                    using (var request = new HttpRequestMessage(HttpMethod.Post,
                        $"https://127.0.0.1:{candidatePort}/exa.language_server_pb.LanguageServerService/GetAllCascadeTrajectories"))
                    {
                        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                        request.Headers.Add("X-Codeium-Csrf-Token", token);
                        using (var response = await http.SendAsync(request, timeout.Token))
                        {
                            if (response.StatusCode != HttpStatusCode.OK) continue;
                            var text = await response.Content.ReadAsStringAsync();
                            if (text.Length > 8_000_000) continue;
                            var rows = AntigravityActivity.Sessions(Store.Json.DeserializeObject(text),
                                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
                            if (rows == null) continue;
                            CachePort(pid, candidatePort);
                            return (pid, rows);
                        }
                    }
                }
                catch { }
            }
            lock (cacheLock) activityServer = null;
            CachePort(0, 0);
            return null;
        }

        /// <summary>新版：读 daemon\hub_*.json，只认进程还活着的、取最新改过的（挑法在 PickHub）</summary>
        static (int pid, string token, int? port)? FindHub(bool includeCli = false)
        {
            try
            {
                var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var dirs = new List<string>
                {
                    System.IO.Path.Combine(profile, ".gemini", "antigravity", "daemon"),
                };
                if (includeCli) dirs.Add(System.IO.Path.Combine(profile, ".gemini", "antigravity-cli", "daemon"));
                var files = new List<(object, DateTime)>();
                foreach (var dir in dirs)
                {
                    if (!System.IO.Directory.Exists(dir)) continue;
                    foreach (var f in System.IO.Directory.GetFiles(dir, "hub_*.json"))
                    {
                        try { files.Add((Store.Json.DeserializeObject(System.IO.File.ReadAllText(f)), System.IO.File.GetLastWriteTimeUtc(f))); } catch { }
                    }
                }
                if (files.Count == 0) return null;
                return PickHub(files, pid =>
                {
                    try { using (var p = System.Diagnostics.Process.GetProcessById(pid)) return !p.HasExited; } catch { return false; }
                });
            }
            catch (Exception e) { Store.Log("读取 Antigravity daemon 文件失败: " + e.Message); return null; }
        }

        /// <summary>旧版：找到 Antigravity 的 language_server 进程，从启动参数 --csrf_token 里取令牌，返回 (pid, 令牌)</summary>
        static (int pid, string token, int? port)? FindServer()
        {
            try
            {
                using (var search = new ManagementObjectSearcher("SELECT ProcessId, CommandLine, ExecutablePath FROM Win32_Process WHERE Name LIKE 'language_server%'"))
                    foreach (ManagementObject p in search.Get())
                    {
                        var path = p["ExecutablePath"] as string ?? "";
                        var cmd = p["CommandLine"] as string ?? "";
                        if (path.IndexOf("antigravity", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var token = Arg(cmd, "--csrf_token") ?? ProcessEnvironment.ReadVariable(Convert.ToInt32(p["ProcessId"]), "ANTIGRAVITY_SERVER_CSRF_TOKEN");
                        if (token != null) return (Convert.ToInt32(p["ProcessId"]), token, null);
                    }
            }
            catch (Exception e) { Store.Log("查找 Antigravity 后台服务失败: " + e.Message); }
            return null;
        }

        static string Arg(string cmd, string name)
        {
            var parts = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim('"')).ToArray();
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].StartsWith(name + "=")) return parts[i].Substring(name.Length + 1);
                if (parts[i] == name && i + 1 < parts.Length) return parts[i + 1];
            }
            return null;
        }

        // ---- 某个进程在 127.0.0.1 上监听的端口（系统的 TCP 连接表）----
        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int af, int tableClass, uint reserved);
        const int AF_INET = 2, TCP_TABLE_OWNER_PID_LISTENER = 3;

        static List<int> ListeningPorts(int pid)
        {
            var ports = new List<int>();
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0);
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buf, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0) != 0) return ports;
                var count = Marshal.ReadInt32(buf);
                for (int i = 0; i < count; i++)
                {
                    // MIB_TCPROW_OWNER_PID：state, localAddr, localPort, remoteAddr, remotePort, owningPid，各 4 字节
                    var row = buf + 4 + i * 24;
                    var addr = (uint)Marshal.ReadInt32(row + 4);
                    var port = ((Marshal.ReadByte(row + 8) << 8) | Marshal.ReadByte(row + 9));
                    var owner = Marshal.ReadInt32(row + 20);
                    if (owner == pid && addr == 0x0100007F) ports.Add(port);   // 127.0.0.1（网络字节序）
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return ports;
        }

        // ---------------- agy CLI 退路：`agy usage --json` ----------------
        static string cachedCli;
        static (string distro, string agy) wslCli;
        static DateTime wslCliCheckedAt = DateTime.MinValue;
        static string wslCliNote = "";

        static string FindCliBinary()
        {
            var o = Environment.GetEnvironmentVariable("CROSSPET_AGY_BIN");
            if (!string.IsNullOrEmpty(o)) return System.IO.File.Exists(o) ? o : null;
            if (cachedCli != null && System.IO.File.Exists(cachedCli) && LooksLikeCli(cachedCli)) return cachedCli;
            cachedCli = null;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                foreach (var name in new[] { "agy.exe", "agy.cmd" })
                    try
                    {
                        var f = System.IO.Path.Combine(dir.Trim(), name);
                        if (System.IO.File.Exists(f) && LooksLikeCli(f)) return cachedCli = f;
                    }
                    catch { }
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var f in new[]
            {
                System.IO.Path.Combine(profile, ".local", "bin", "agy.exe"),
                System.IO.Path.Combine(profile, ".gemini", "antigravity-cli", "bin", "agy.exe"),
                System.IO.Path.Combine(local, "agy", "bin", "agy.exe"),
                System.IO.Path.Combine(local, "Programs", "antigravity-cli", "agy.exe"),
            })
                if (System.IO.File.Exists(f) && LooksLikeCli(f)) return cachedCli = f;
            return null;
        }

        static bool LooksLikeCli(string exe) => LooksLikeCliPath(exe, System.IO.File.Exists);

        static void ForgetCli() { cachedCli = null; }

        static void KillTree(System.Diagnostics.Process p)
        {
            try
            {
                if (p.HasExited) return;
                using (var k = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("taskkill.exe", $"/T /F /PID {p.Id}") { UseShellExecute = false, CreateNoWindow = true }))
                    k?.WaitForExit(3000);
            }
            catch { }
            try { if (!p.HasExited) p.Kill(); } catch { }
        }

        static Task<(Dictionary<string, object> quota, string error, int ms)> QueryCli(string binary, int timeoutMs = 20000)
        {
            var cmd = binary.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
            return RunCli(cmd ? "cmd.exe" : binary, cmd ? $"/d /s /c \"\"{binary}\" usage --json\"" : "usage --json", timeoutMs);
        }

        static async Task<(Dictionary<string, object> quota, string error, int ms)> RunCli(string file, string args, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = file, Arguments = args,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            System.Diagnostics.Process p;
            try { p = System.Diagnostics.Process.Start(psi); }
            catch (Exception e) { return (null, "起不来 agy：" + e.Message, (int)sw.ElapsedMilliseconds); }
            int probeId = 0;
            try { probeId = p.Id; } catch { }
            MarkProbeStart(probeId);
            try
            {
                var errBuf = new StringBuilder();
                p.ErrorDataReceived += (_, e) => { if (e.Data != null && errBuf.Length < 1024) errBuf.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                var read = Task.Run(() => p.StandardOutput.ReadToEnd());
                var winner = await Task.WhenAny(read, Task.Delay(timeoutMs));
                if (winner != read) return (null, $"超时（{timeoutMs / 1000} 秒没回）", (int)sw.ElapsedMilliseconds);
                var stdout = read.Result;
                var root = ExtractJsonObject(stdout, Store.Json.DeserializeObject);
                if (root != null)
                {
                    if (root.TryGetValue("status", out var st) && st is string ss && ss.Length > 0 && ss != "SUCCESS")
                        return (null, root.TryGetValue("error", out var ev) && ev is string es && es.Length > 0 ? es : $"agy usage 状态 {ss}", (int)sw.ElapsedMilliseconds);
                    var parsed = Parse(root);
                    if (parsed != null) return (parsed, null, (int)sw.ElapsedMilliseconds);
                    return (null, "agy usage 没给额度", (int)sw.ElapsedMilliseconds);
                }
                var errLast = errBuf.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (errLast != null) return (null, errLast, (int)sw.ElapsedMilliseconds);
                return (null, string.IsNullOrWhiteSpace(stdout) ? "agy usage 没有输出" : "agy usage 输出不是 JSON", (int)sw.ElapsedMilliseconds);
            }
            catch (Exception e) { return (null, "问 agy 出错：" + e.Message, (int)sw.ElapsedMilliseconds); }
            finally
            {
                _ = Task.Run(() =>
                {
                    try { ProcessStop.Stop(p, null, 200, KillTree); }
                    finally { MarkProbeEnd(probeId); p.Dispose(); }
                });
            }
        }

        static async Task<(Dictionary<string, object> quota, string error, int ms)> QueryWslCli(int timeoutMs = 20000)
        {
            var (distro, agy) = FindWslCli();
            if (distro == null) return (null, null, 0);
            return await RunCli("wsl.exe", $"-d {distro} -e bash -lic \"exec '{agy}' usage --json\"", timeoutMs);
        }

        static (string distro, string agy) FindWslCli()
        {
            if (!(WslRunning("vmmemWSL") || WslRunning("vmmem"))) { wslCliNote = ""; return (null, null); }
            if ((DateTime.UtcNow - wslCliCheckedAt).TotalMinutes < 10) return wslCli;
            wslCliCheckedAt = DateTime.UtcNow; wslCli = (null, null); wslCliNote = "";
            foreach (var d in RunSimple("wsl.exe", "-l --running -q", Encoding.Unicode).Replace("\0", "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                var path = RunSimple("wsl.exe", $"-d {d} -e bash -lic \"command -v agy\"", Encoding.UTF8)
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).LastOrDefault(x => x.StartsWith("/"));
                if (path == null) continue;
                wslCli = (d, path); wslCliNote = $"WSL {d}";
                break;
            }
            return wslCli;
        }

        static string RunSimple(string file, string args, Encoding enc)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = enc };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    p.ErrorDataReceived += (_, __) => { }; p.BeginErrorReadLine();
                    var t = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(8000)) KillTree(p);
                    return t.Wait(1000) ? t.Result : "";
                }
            }
            catch { return ""; }
        }

        static bool WslRunning(string name)
        {
            var ps = System.Diagnostics.Process.GetProcessesByName(name);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }
    }
}
