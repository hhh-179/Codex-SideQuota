using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DeepSeekQuotaBar
{
    /// <summary>Reads local credentials without ever writing them to logs or status files.</summary>
    internal static class Credentials
    {
        // 旧 DPAPI 熵保持不变，用于兼容 v1.0 遗留缓存文件。
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DeepSeekQuotaBar.platform.v1");
        private const string CredentialTarget = "SideQuota/platform";
        private const string LegacyCredentialTarget = "DeepSeekQuotaBar/platform";
        private static bool _legacyDataMigrationChecked;
        private const uint CredTypeGeneric = 1;
        private const uint CredPersistLocalMachine = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NativeCredential
        {
            public uint Flags;
            public uint Type;
            [MarshalAs(UnmanagedType.LPWStr)] public string TargetName;
            [MarshalAs(UnmanagedType.LPWStr)] public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            [MarshalAs(UnmanagedType.LPWStr)] public string TargetAlias;
            [MarshalAs(UnmanagedType.LPWStr)] public string UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWrite(ref NativeCredential credential, uint flags);

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDelete(string target, uint type, uint flags);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr buffer);

        public static string AppDataDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string dir = Path.Combine(root, "SideQuota");
                Directory.CreateDirectory(dir);
                TryMigrateLegacyData(Path.Combine(root, "DeepSeekQuotaBar"), dir);
                return dir;
            }
        }

        /// <summary>v3.0.0 更名：首次运行时把旧目录的状态、日志、位置和兼容缓存复制到新目录，旧目录保留作备份。</summary>
        private static void TryMigrateLegacyData(string legacyDir, string newDir)
        {
            if (_legacyDataMigrationChecked) return;
            _legacyDataMigrationChecked = true;
            try
            {
                if (!Directory.Exists(legacyDir)) return;
                foreach (string name in new[] { "status.json", "quota.log", "position.txt", "platform.bin" })
                {
                    string src = Path.Combine(legacyDir, name);
                    string dst = Path.Combine(newDir, name);
                    if (File.Exists(src) && !File.Exists(dst)) File.Copy(src, dst, false);
                }
            }
            catch { }
        }

        private static string CachePath
        {
            get { return Path.Combine(AppDataDirectory, "platform.bin"); }
        }

        public static string PlatformCacheState()
        {
            try
            {
                string token;
                bool fromVault = TryReadCredential(out token) && !String.IsNullOrWhiteSpace(token);
                if (!fromVault)
                {
                    token = ReadPlatformToken();
                    return token == null ? "missing" : "dpapi (" + token.Length + " characters)";
                }
                return "credential-manager (" + token.Length + " characters)";
            }
            catch
            {
                return "unreadable";
            }
        }

        public static string ReadApiKey()
        {
            string env = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
            if (String.IsNullOrWhiteSpace(env)) env = Environment.GetEnvironmentVariable("DEEPSEEK_KEY");
            if (!String.IsNullOrWhiteSpace(env)) return env.Trim().Trim('"', '\'');

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string config = Path.Combine(home, ".codex", "config.toml");
            if (!File.Exists(config)) return null;

            string section = "";
            foreach (string raw in File.ReadLines(config, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Trim('[', ']').Trim();
                    continue;
                }
                if (!String.Equals(section, "model_providers.deepseek", StringComparison.OrdinalIgnoreCase)) continue;
                int eq = line.IndexOf('=');
                if (eq < 1) continue;
                string key = line.Substring(0, eq).Trim().Trim('"');
                if (key != "experimental_bearer_token" && key != "api_key") continue;
                string value = line.Substring(eq + 1).Trim();
                if (value.Length >= 2 && (value[0] == '"' || value[0] == '\''))
                {
                    char quote = value[0];
                    int end = value.IndexOf(quote, 1);
                    if (end > 1) value = value.Substring(1, end - 1);
                }
                else
                {
                    int hash = value.IndexOf('#');
                    if (hash >= 0) value = value.Substring(0, hash).Trim();
                }
                if (!String.IsNullOrWhiteSpace(value)) return value;
            }
            return null;
        }

        public static string ReadPlatformToken()
        {
            string env = Environment.GetEnvironmentVariable("DEEPSEEK_PLATFORM_TOKEN");
            if (String.IsNullOrWhiteSpace(env)) env = Environment.GetEnvironmentVariable("DEEPSEEK_USER_TOKEN");
            if (!String.IsNullOrWhiteSpace(env)) return env.Trim().Trim('"', '\'');

            string vaultToken;
            if (TryReadCredential(out vaultToken) && !String.IsNullOrWhiteSpace(vaultToken)) return vaultToken;
            if (!File.Exists(CachePath)) return null;

            // Compatibility with v1.0 builds that stored the session in a DPAPI file.
            byte[] protectedBytes = Convert.FromBase64String(File.ReadAllText(CachePath, Encoding.ASCII));
            byte[] clear = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            try
            {
                string token = Encoding.UTF8.GetString(clear).Trim();
                return token.Length == 0 ? null : token;
            }
            finally
            {
                Array.Clear(clear, 0, clear.Length);
            }
        }

        public static void StorePlatformToken(string token)
        {
            if (String.IsNullOrWhiteSpace(token)) throw new ArgumentException("Token is empty");
            token = token.Trim();
            if (TryStoreCredential(token))
            {
                // The Windows vault works for Explorer launches and restricted tools.
                // Remove the old file whose DPAPI key was bound to the writer's logon token.
                try { if (File.Exists(CachePath)) File.Delete(CachePath); } catch { }
                return;
            }

            // Fallback for systems where the Credential Manager is unavailable.
            byte[] clear = Encoding.UTF8.GetBytes(token);
            try
            {
                byte[] protectedBytes = ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser);
                string temporary = CachePath + ".tmp";
                File.WriteAllText(temporary, Convert.ToBase64String(protectedBytes), Encoding.ASCII);
                if (File.Exists(CachePath)) File.Replace(temporary, CachePath, null);
                else File.Move(temporary, CachePath);
            }
            finally
            {
                Array.Clear(clear, 0, clear.Length);
            }
        }

        public static void ClearPlatformToken()
        {
            try { CredDelete(CredentialTarget, CredTypeGeneric, 0); } catch { }
            try { CredDelete(LegacyCredentialTarget, CredTypeGeneric, 0); } catch { }
            if (File.Exists(CachePath)) File.Delete(CachePath);
        }

        private static bool TryStoreCredential(string token)
        {
            byte[] blob = Encoding.Unicode.GetBytes(token);
            IntPtr nativeBlob = Marshal.AllocHGlobal(blob.Length);
            try
            {
                Marshal.Copy(blob, 0, nativeBlob, blob.Length);
                NativeCredential credential = new NativeCredential();
                credential.Type = CredTypeGeneric;
                credential.TargetName = CredentialTarget;
                credential.Comment = "DeepSeek platform billing session for SideQuota";
                credential.UserName = "SideQuota";
                credential.CredentialBlobSize = (uint)blob.Length;
                credential.CredentialBlob = nativeBlob;
                credential.Persist = CredPersistLocalMachine;
                return CredWrite(ref credential, 0);
            }
            catch { return false; }
            finally
            {
                for (int i = 0; i < blob.Length; i++) Marshal.WriteByte(nativeBlob, i, 0);
                Marshal.FreeHGlobal(nativeBlob);
                Array.Clear(blob, 0, blob.Length);
            }
        }

        private static bool TryReadCredential(out string token)
        {
            token = null;
            if (TryReadCredentialTarget(CredentialTarget, out token) && !String.IsNullOrWhiteSpace(token)) return true;
            // 兼容旧版 DeepSeekQuotaBar/platform：首次读取时迁移到新条目并清理旧条目。
            if (TryReadCredentialTarget(LegacyCredentialTarget, out token) && !String.IsNullOrWhiteSpace(token))
            {
                try
                {
                    if (TryStoreCredential(token))
                    {
                        try { CredDelete(LegacyCredentialTarget, CredTypeGeneric, 0); } catch { }
                    }
                }
                catch { }
                return true;
            }
            return false;
        }

        private static bool TryReadCredentialTarget(string target, out string token)
        {
            token = null;
            IntPtr pointer;
            try
            {
                if (!CredRead(target, CredTypeGeneric, 0, out pointer)) return false;
            }
            catch { return false; }
            try
            {
                NativeCredential credential = (NativeCredential)Marshal.PtrToStructure(pointer, typeof(NativeCredential));
                if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0 || credential.CredentialBlobSize > 8192) return true;
                byte[] blob = new byte[(int)credential.CredentialBlobSize];
                Marshal.Copy(credential.CredentialBlob, blob, 0, blob.Length);
                try { token = Encoding.Unicode.GetString(blob).TrimEnd('\0'); }
                finally { Array.Clear(blob, 0, blob.Length); }
                return true;
            }
            catch { return false; }
            finally { CredFree(pointer); }
        }
    }
}
