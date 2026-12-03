using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using CrossPet;

static class ProcessEnvironmentChecks
{
    const string FixtureArgument = "--process-environment-fixture";

    // Main(string[] args): if (ProcessEnvironmentChecks.RunFixtureIfRequested(args)) return 0;
    public static bool RunFixtureIfRequested(string[] args)
    {
        if (args.Length != 1 || args[0] != FixtureArgument) return false;
        Console.WriteLine("ready");
        Console.ReadLine();
        return true;
    }

    public static void Run(Action<string, bool> check)
    {
        check("进程环境：无效 PID、变量名不读取", ProcessEnvironment.ReadVariable(0, "TOKEN") == null
            && ProcessEnvironment.ReadVariable(-1, "TOKEN") == null
            && ProcessEnvironment.ReadVariable(1, null) == null
            && ProcessEnvironment.ReadVariable(1, "") == null
            && ProcessEnvironment.ReadVariable(1, "A=B") == null
            && ProcessEnvironment.ReadVariable(1, "A\0B") == null);
        if (Environment.OSVersion.Platform != PlatformID.Win32NT)
        {
            check("进程环境：非 Windows 安全返回 null（原生读取待 Windows 验证）",
                ProcessEnvironment.ReadVariable(Process.GetCurrentProcess().Id, "PATH") == null);
            return;
        }

        string name = "CROSSPET_TEST_TOKEN_" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        string value = "fake-token-中文-" + Guid.NewGuid().ToString("N") + "=suffix" + new string('x', 8192);
        Process child = null;
        try
        {
            string executable;
            using (var self = Process.GetCurrentProcess()) executable = self.MainModule.FileName;
            bool dotnet = string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase);
            var start = new ProcessStartInfo(executable,
                (dotnet ? "\"" + Assembly.GetEntryAssembly().Location + "\" " : "") + FixtureArgument)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            };
            // The synthetic token never enters command-line arguments or test output.
            start.EnvironmentVariables[name] = value;
            start.EnvironmentVariables[name + "_SUFFIX"] = "other-value";
            child = Process.Start(start);
            var ready = child.StandardOutput.ReadLineAsync();
            bool started = ready.Wait(10000) && ready.Result == "ready";
            check("进程环境：同用户子进程就绪", started);
            if (!started) return;
            check("进程环境：读取子进程变量（Unicode、等号、跨页长值）",
                ProcessEnvironment.ReadVariable(child.Id, name) == value);
            check("进程环境：Windows 变量名忽略大小写",
                ProcessEnvironment.ReadVariable(child.Id, name.ToLowerInvariant()) == value);
            check("进程环境：不存在及前缀名称返回 null",
                ProcessEnvironment.ReadVariable(child.Id, name + "_MISSING") == null
                && ProcessEnvironment.ReadVariable(child.Id, name.Substring(0, name.Length - 1)) == null);
            child.StandardInput.WriteLine();
            child.StandardInput.Flush();
            bool exited = child.WaitForExit(5000);
            check("进程环境：已退出子进程返回 null", exited && ProcessEnvironment.ReadVariable(child.Id, name) == null);
        }
        catch (Exception) { check("进程环境：Windows 子进程读取未完成", false); }
        finally
        {
            if (child != null)
            {
                try { if (!child.HasExited) { child.Kill(); child.WaitForExit(5000); } }
                catch (Exception) { }
                child.Dispose();
            }
        }
    }
}
