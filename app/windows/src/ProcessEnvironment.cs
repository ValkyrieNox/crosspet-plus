using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace CrossPet
{
    // Read-only, best-effort access to a same-user process. Never log or cache the result.
    static class ProcessEnvironment
    {
        const uint QueryInformation = 0x0400, VmRead = 0x0010, TokenQuery = 0x0008;
        const int MaxEnvironmentBytes = 1024 * 1024;

        public static string ReadVariable(int pid, string name)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || pid <= 0
                || string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { '=', '\0' }) >= 0) return null;
            IntPtr process = IntPtr.Zero;
            try
            {
                process = OpenProcess(QueryInformation | VmRead, false, pid);
                if (process == IntPtr.Zero || !SameUser(process)) return null;

                bool wow64;
                if (!IsWow64Process(process, out wow64)) return null;
                // A 32-bit reader cannot address a native 64-bit process. CrossPet ships Prefer32Bit=false.
                if (IntPtr.Size == 4 && Environment.Is64BitOperatingSystem && !wow64) return null;
                bool target32 = IntPtr.Size == 4 || wow64;
                IntPtr peb;
                int returned;
                if (IntPtr.Size == 8 && target32)
                {
                    if (NtQueryWow64Information(process, 26, out peb, IntPtr.Size, out returned) != 0) return null;
                }
                else
                {
                    ProcessBasicInformation basic;
                    if (NtQueryInformationProcess(process, 0, out basic,
                        Marshal.SizeOf(typeof(ProcessBasicInformation)), out returned) != 0) return null;
                    peb = basic.Peb;
                }
                if (peb == IntPtr.Zero) return null;
                // PEB.ProcessParameters and RTL_USER_PROCESS_PARAMETERS.Environment have the
                // same layouts on x64 and ARM64; WOW64 uses the 32-bit layout.
                IntPtr parameters = ReadPointer(process, Add(peb, target32 ? 0x10 : 0x20), target32);
                if (parameters == IntPtr.Zero) return null;
                IntPtr environment = ReadPointer(process, Add(parameters, target32 ? 0x48 : 0x80), target32);
                if (environment == IntPtr.Zero || (environment.ToInt64() & 1) != 0) return null;
                return ReadEnvironment(process, environment, name);
            }
            catch (Exception) { return null; } // Exited processes, denied access, and unsupported native APIs are normal.
            finally { if (process != IntPtr.Zero) CloseHandle(process); }
        }

        static string ReadEnvironment(IntPtr process, IntPtr address, string name)
        {
            var entry = new StringBuilder();
            var buffer = new byte[4096];
            for (int total = 0; total < MaxEnvironmentBytes;)
            {
                // Never cross a page: an environment block can end immediately before an unreadable page.
                int count = Math.Min(buffer.Length - (int)(address.ToInt64() & 4095), MaxEnvironmentBytes - total);
                UIntPtr read;
                if (!ReadProcessMemory(process, address, buffer, new UIntPtr((uint)count), out read)
                    || read.ToUInt64() != (ulong)count) return null;
                for (int i = 0; i < count; i += 2)
                {
                    char c = (char)(buffer[i] | buffer[i + 1] << 8);
                    if (c != '\0') { entry.Append(c); continue; }
                    if (entry.Length == 0) return null; // Double NUL terminates the environment.
                    // Values may contain '='. Drive-current-directory entries begin with '=' and cannot match.
                    if (entry.Length > name.Length && entry[name.Length] == '='
                        && string.Equals(entry.ToString(0, name.Length), name, StringComparison.OrdinalIgnoreCase))
                        return entry.ToString(name.Length + 1, entry.Length - name.Length - 1);
                    entry.Clear();
                }
                total += count;
                address = Add(address, count);
            }
            return null;
        }

        static IntPtr ReadPointer(IntPtr process, IntPtr address, bool target32)
        {
            var buffer = new byte[target32 ? 4 : 8];
            UIntPtr read;
            if (!ReadProcessMemory(process, address, buffer, new UIntPtr((uint)buffer.Length), out read)
                || read.ToUInt64() != (ulong)buffer.Length) return IntPtr.Zero;
            if (!target32) return new IntPtr(BitConverter.ToInt64(buffer, 0));
            uint value = BitConverter.ToUInt32(buffer, 0);
            return IntPtr.Size == 8 ? new IntPtr((long)value) : new IntPtr(unchecked((int)value));
        }

        static IntPtr Add(IntPtr address, int offset)
        {
            return IntPtr.Size == 8 ? new IntPtr(checked(address.ToInt64() + offset))
                : new IntPtr(unchecked(address.ToInt32() + offset));
        }

        static bool SameUser(IntPtr process)
        {
            IntPtr token;
            if (!OpenProcessToken(process, TokenQuery, out token)) return false;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                int size;
                GetTokenInformation(token, 1, IntPtr.Zero, 0, out size); // TokenUser
                if (size <= 0 || size > 65536) return false;
                buffer = Marshal.AllocHGlobal(size);
                if (!GetTokenInformation(token, 1, buffer, size, out size)) return false;
                var owner = new SecurityIdentifier(Marshal.ReadIntPtr(buffer));
                using (var current = WindowsIdentity.GetCurrent()) return owner.Equals(current.User);
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                CloseHandle(token);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProcessBasicInformation
        {
            public IntPtr ExitStatus, Peb, AffinityMask, BasePriority, ProcessId, ParentProcessId;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inheritHandle, int pid);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool IsWow64Process(IntPtr process, out bool wow64);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr read);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr buffer, int size, out int needed);
        [DllImport("ntdll.dll")]
        static extern int NtQueryInformationProcess(IntPtr process, int infoClass, out ProcessBasicInformation info, int size, out int returned);
        [DllImport("ntdll.dll", EntryPoint = "NtQueryInformationProcess")]
        static extern int NtQueryWow64Information(IntPtr process, int infoClass, out IntPtr info, int size, out int returned);
    }
}
