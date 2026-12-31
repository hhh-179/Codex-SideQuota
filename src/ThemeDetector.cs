using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace DeepSeekQuotaBar
{
    internal enum CodexTheme
    {
        Light,
        Dark
    }

    /// <summary>
    /// 只读检测 Codex 桌面版当前生效的外观：
    /// 1) %USERPROFILE%\.codex\config.toml 中 [desktop] 小节的 appearanceTheme = "system" | "light" | "dark"
    ///    （同时兼容旧版 / 顶层写法；两处同时存在时以 [desktop] 为准）；
    /// 2) 为 system（或缺失）时读取 Windows HKCU\...\Themes\Personalize\AppsUseLightTheme：0 深色、1 浅色。
    /// 不写回 Codex 配置，不需要管理员权限。
    /// </summary>
    internal static class ThemeDetector
    {
        private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private static string _cachedConfigPath;
        private static long _cachedWriteTicks = -1;
        private static long _cachedLength = -1;
        private static string _cachedConfigured = "system";
        private static bool _hasCachedConfig;

        public static string ConfigPath
        {
            get
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(home, ".codex", "config.toml");
            }
        }

        public static CodexTheme DetectEffectiveTheme(CodexTheme fallback)
        {
            string configured;
            try { configured = ReadConfiguredThemeCached(ConfigPath); }
            catch { return fallback; }
            object appsUseLightTheme = null;
            try { appsUseLightTheme = ReadAppsUseLightTheme(); }
            catch { }
            return ResolveEffectiveTheme(configured, appsUseLightTheme, fallback);
        }

        internal static string ReadConfiguredTheme(string configPath)
        {
            if (String.IsNullOrEmpty(configPath) || !File.Exists(configPath)) return "system";
            return ParseConfiguredTheme(File.ReadLines(configPath, Encoding.UTF8));
        }

        /// <summary>
        /// 高频检测专用：先比较 config.toml 的修改时间与长度，未变化时直接复用上次解析结果，
        /// 避免每 150 ms 重新打开并解析整个文件。读取中途遇到写入冲突时沿用上次缓存值。
        /// </summary>
        internal static string ReadConfiguredThemeCached(string configPath)
        {
            if (String.IsNullOrEmpty(configPath)) return "system";
            try
            {
                FileInfo info = new FileInfo(configPath);
                if (!info.Exists)
                {
                    _hasCachedConfig = false;
                    _cachedConfigPath = configPath;
                    _cachedConfigured = "system";
                    return "system";
                }
                long writeTicks = info.LastWriteTimeUtc.Ticks;
                long length = info.Length;
                if (_hasCachedConfig && String.Equals(_cachedConfigPath, configPath, StringComparison.Ordinal)
                    && _cachedWriteTicks == writeTicks && _cachedLength == length)
                    return _cachedConfigured;
                string value = ReadConfiguredTheme(configPath);
                _cachedConfigPath = configPath;
                _cachedWriteTicks = writeTicks;
                _cachedLength = length;
                _cachedConfigured = value;
                _hasCachedConfig = true;
                return value;
            }
            catch
            {
                if (_hasCachedConfig && String.Equals(_cachedConfigPath, configPath, StringComparison.Ordinal))
                    return _cachedConfigured;
                return "system";
            }
        }

        /// <summary>
        /// 解析 TOML：Codex 桌面版把外观设置写在 [desktop] 表里（如 config.toml 中
        /// [desktop] 下的 appearanceTheme = "dark"）。同时兼容顶层 appearanceTheme；
        /// 其他表（[model_providers.*]、[features] 等）里的同名键忽略。
        /// </summary>
        internal static string ParseConfiguredTheme(IEnumerable<string> lines)
        {
            if (lines == null) return "system";
            string section = "";
            string rootValue = null;
            string desktopValue = null;
            foreach (string raw in lines)
            {
                if (raw == null) continue;
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("["))
                {
                    int close = line.IndexOf(']');
                    section = close > 1 ? line.Substring(1, close - 1).Trim() : "";
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq < 1) continue;
                string key = line.Substring(0, eq).Trim().Trim('"', '\'');
                if (!String.Equals(key, "appearanceTheme", StringComparison.OrdinalIgnoreCase)) continue;
                bool isRoot = section.Length == 0;
                bool isDesktop = String.Equals(section, "desktop", StringComparison.OrdinalIgnoreCase);
                if (!isRoot && !isDesktop) continue;
                string value = line.Substring(eq + 1).Trim();
                if (value.Length > 0 && (value[0] == '"' || value[0] == '\''))
                {
                    char quote = value[0];
                    int end = value.IndexOf(quote, 1);
                    if (end < 0) continue;
                    value = value.Substring(1, end - 1);
                }
                else
                {
                    int hash = value.IndexOf('#');
                    if (hash >= 0) value = value.Substring(0, hash).Trim();
                }
                value = value.Trim().ToLowerInvariant();
                if (value != "dark" && value != "light" && value != "system") value = "system";
                if (isDesktop) desktopValue = value;
                else if (rootValue == null) rootValue = value;
            }
            if (desktopValue != null) return desktopValue;
            if (rootValue != null) return rootValue;
            return "system";
        }

        internal static object ReadAppsUseLightTheme()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, false))
            {
                if (key == null) return null;
                return key.GetValue("AppsUseLightTheme");
            }
        }

        internal static CodexTheme ResolveEffectiveTheme(string configured, object appsUseLightTheme, CodexTheme fallback)
        {
            string mode = (configured ?? "system").Trim().Trim('"', '\'').ToLowerInvariant();
            if (mode == "dark") return CodexTheme.Dark;
            if (mode == "light") return CodexTheme.Light;
            if (appsUseLightTheme != null)
            {
                try
                {
                    int value = Convert.ToInt32(appsUseLightTheme, CultureInfo.InvariantCulture);
                    return value == 0 ? CodexTheme.Dark : CodexTheme.Light;
                }
                catch { }
            }
            return fallback;
        }

        internal static bool SelfTest()
        {
            try
            {
                if (ParseConfiguredTheme(new[] { "appearanceTheme = \"dark\"" }) != "dark") return false;
                if (ParseConfiguredTheme(new[] { "appearanceTheme = 'light' # comment" }) != "light") return false;
                if (ParseConfiguredTheme(new[] { "appearanceTheme = \"system\"" }) != "system") return false;
                if (ParseConfiguredTheme(new[] { "# appearanceTheme = \"dark\"", "appearanceTheme = \"light\"" }) != "light") return false;
                if (ParseConfiguredTheme(new[] { "appearanceTheme = dark # bare value" }) != "dark") return false;
                if (ParseConfiguredTheme(new[] { "[model_providers.deepseek]", "appearanceTheme = \"dark\"" }) != "system") return false;
                if (ParseConfiguredTheme(new[] { "model_provider = \"deepseek\"" }) != "system") return false;
                // Codex 桌面版实际写入位置：[desktop] 表内。
                if (ParseConfiguredTheme(new[] { "model_provider = \"deepseek\"", "[desktop]", "appearanceTheme = \"dark\"" }) != "dark") return false;
                if (ParseConfiguredTheme(new[] { "[desktop]", "appearanceTheme = \"light\"" }) != "light") return false;
                if (ParseConfiguredTheme(new[] { "[desktop]", "appearanceTheme = \"system\"" }) != "system") return false;
                // [desktop] 优先于顶层；其他表不参与。
                if (ParseConfiguredTheme(new[] { "appearanceTheme = \"light\"", "[desktop]", "appearanceTheme = \"dark\"" }) != "dark") return false;
                if (ParseConfiguredTheme(new[] { "appearanceTheme = \"dark\"", "[desktop]", "appearanceTheme = \"system\"" }) != "system") return false;
                if (ParseConfiguredTheme(new[] { "[desktop]", "sansFontSize = 14", "[features]", "appearanceTheme = \"dark\"" }) != "system") return false;

                // 显式 dark / light 优先于 Windows 系统主题。
                if (ResolveEffectiveTheme("dark", 1, CodexTheme.Light) != CodexTheme.Dark) return false;
                if (ResolveEffectiveTheme("light", 0, CodexTheme.Dark) != CodexTheme.Light) return false;
                // system 跟随 AppsUseLightTheme：0 = 深色，1 = 浅色。
                if (ResolveEffectiveTheme("system", 0, CodexTheme.Light) != CodexTheme.Dark) return false;
                if (ResolveEffectiveTheme("system", 1, CodexTheme.Dark) != CodexTheme.Light) return false;
                if (ResolveEffectiveTheme("system", 0L, CodexTheme.Light) != CodexTheme.Dark) return false;
                // 系统值读不到时保留上一次主题。
                if (ResolveEffectiveTheme("system", null, CodexTheme.Dark) != CodexTheme.Dark) return false;
                if (ResolveEffectiveTheme("system", null, CodexTheme.Light) != CodexTheme.Light) return false;
                return true;
            }
            catch { return false; }
        }
    }
}
