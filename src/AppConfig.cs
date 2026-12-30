using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace PCoreBinder
{
    [DataContract]
    public class PresetItem
    {
        [DataMember]
        public string ProcessName { get; set; }

        [DataMember]
        public string DisplayName { get; set; }

        [DataMember]
        public bool Enabled { get; set; }

        [DataMember]
        public string Note { get; set; }

        // 以下为运行期状态（不序列化到 JSON）
        public string RuntimeStatusText { get; set; }
        public string RuntimeStatusKind { get; set; } // "idle" / "waiting" / "pcore" / "shield" / "error"
        public int RuntimePid { get; set; }

        public PresetItem()
        {
            ProcessName = string.Empty;
            DisplayName = string.Empty;
            Enabled = true;
            Note = string.Empty;
            RuntimeStatusText = "未运行";
            RuntimeStatusKind = "idle";
            RuntimePid = 0;
        }
    }

    [DataContract]
    public class BackgroundRuleItem
    {
        [DataMember]
        public string ProcessName { get; set; }

        [DataMember]
        public string DisplayName { get; set; }

        [DataMember]
        public string Category { get; set; }

        [DataMember]
        public bool Enabled { get; set; }

        public string RuntimeStatusText { get; set; }
        public string RuntimeStatusKind { get; set; } // "idle" / "ecore" / "normal" / "shield"
        public int RuntimeCount { get; set; }

        public BackgroundRuleItem()
        {
            ProcessName = string.Empty;
            DisplayName = string.Empty;
            Category = "自定义";
            Enabled = true;
            RuntimeStatusText = "未运行";
            RuntimeStatusKind = "idle";
            RuntimeCount = 0;
        }
    }

    [DataContract]
    public class AppConfig
    {
        [DataMember]
        public bool AutoMonitorEnabled { get; set; }

        [DataMember]
        public int BindDelaySeconds { get; set; }

        [DataMember]
        public bool UseSoftCpuSets { get; set; }

        [DataMember]
        public bool PrimaryThreadsOnly { get; set; }

        [DataMember]
        public bool SilentMode { get; set; }

        [DataMember]
        public bool RestoreOnExit { get; set; }

        [DataMember]
        public bool AutoDemoteBgOnGame { get; set; }

        [DataMember]
        public List<PresetItem> Presets { get; set; }

        [DataMember]
        public List<BackgroundRuleItem> BackgroundRules { get; set; }

        // 仅本次会话有效。加载失败后即便锁已释放，也不允许默认配置覆盖原文件。
        public bool LoadFailed { get; private set; }
        public string LoadWarning { get; private set; }

        public AppConfig()
        {
            SetDefaults();
        }

        // DataContractJsonSerializer 不运行构造函数。旧版配置缺字段时沿用安全默认值。
        [OnDeserializing]
        private void BeforeRead(StreamingContext context)
        {
            SetDefaults();
            BackgroundRules = null; // 区分旧版未包含规则与用户主动清空列表
        }

        private void SetDefaults()
        {
            AutoMonitorEnabled = true;
            BindDelaySeconds = 3;
            UseSoftCpuSets = false;
            PrimaryThreadsOnly = false;
            SilentMode = true;
            RestoreOnExit = true;
            AutoDemoteBgOnGame = false;
            Presets = new List<PresetItem>();
            BackgroundRules = new List<BackgroundRuleItem>();
        }

        public static string DefaultConfigPath
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
            }
        }

        public static AppConfig CreateDefault()
        {
            AppConfig cfg = new AppConfig();
            cfg.BackgroundRules = CreateDefaultBackgroundRules();
            return cfg;
        }

        public static List<BackgroundRuleItem> CreateDefaultBackgroundRules()
        {
            List<BackgroundRuleItem> list = new List<BackgroundRuleItem>();
            AddBg(list, "msedge.exe", "Microsoft Edge 浏览器", "浏览器", true);
            AddBg(list, "chrome.exe", "Google Chrome 浏览器", "浏览器", true);
            AddBg(list, "firefox.exe", "Mozilla Firefox 浏览器", "浏览器", true);
            AddBg(list, "WeChat.exe", "微信 PC 版", "聊天语音", true);
            AddBg(list, "Weixin.exe", "微信新版 (Weixin)", "聊天语音", true);
            AddBg(list, "QQ.exe", "腾讯 QQ", "聊天语音", true);
            AddBg(list, "Discord.exe", "Discord 语音", "聊天语音", true);
            AddBg(list, "KOOK.exe", "KOOK 开黑啦", "聊天语音", true);
            AddBg(list, "YY.exe", "YY 语音", "聊天语音", true);
            AddBg(list, "steamwebhelper.exe", "Steam 商店网页渲染层", "游戏平台", true);
            AddBg(list, "EpicWebHelper.exe", "Epic 商店网页渲染层", "游戏平台", true);
            AddBg(list, "CloudMusic.exe", "网易云音乐", "影音壁纸", true);
            AddBg(list, "QQMusic.exe", "QQ 音乐", "影音壁纸", true);
            AddBg(list, "wallpaper32.exe", "Wallpaper Engine (32 位)", "影音壁纸", true);
            AddBg(list, "wallpaper64.exe", "Wallpaper Engine (64 位)", "影音壁纸", true);
            AddBg(list, "BaiduNetdisk.exe", "百度网盘", "网盘下载", true);
            return list;
        }

        private static void AddBg(List<BackgroundRuleItem> list, string exe, string name, string cat, bool enabled)
        {
            BackgroundRuleItem item = new BackgroundRuleItem();
            item.ProcessName = exe;
            item.DisplayName = name;
            item.Category = cat;
            item.Enabled = enabled;
            list.Add(item);
        }

        public static AppConfig Load(string path)
        {
            byte[] bytes = null;
            try
            {
                // File.Exists 遇到权限错误也会返回 false，只有明确不存在才按首次运行处理。
                bytes = File.ReadAllBytes(path);
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppConfig));
                using (MemoryStream ms = new MemoryStream(bytes))
                using (System.Xml.XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(
                    ms, System.Xml.XmlDictionaryReaderQuotas.Max))
                {
                    reader.MoveToContent();
                    if (reader.GetAttribute("type") != "object")
                        throw new SerializationException("配置根节点必须是 JSON 对象");
                    AppConfig cfg = serializer.ReadObject(reader) as AppConfig;
                    if (cfg == null || reader.MoveToContent() != System.Xml.XmlNodeType.None)
                        throw new SerializationException("配置内容不完整或含有多余数据");
                    if (cfg.Presets == null)
                    {
                        cfg.Presets = new List<PresetItem>();
                    }
                    if (cfg.BackgroundRules == null)
                    {
                        cfg.BackgroundRules = CreateDefaultBackgroundRules();
                    }
                    cfg.Presets.RemoveAll(delegate(PresetItem item)
                    {
                        return item == null || !ValidProcessName(item.ProcessName);
                    });
                    cfg.BackgroundRules.RemoveAll(delegate(BackgroundRuleItem rule)
                    {
                        return rule == null || !ValidProcessName(rule.ProcessName);
                    });
                    foreach (PresetItem item in cfg.Presets)
                    {
                        item.RuntimeStatusText = "未运行";
                        item.RuntimeStatusKind = "idle";
                    }
                    foreach (BackgroundRuleItem rule in cfg.BackgroundRules)
                    {
                        rule.RuntimeStatusText = "未运行";
                        rule.RuntimeStatusKind = "idle";
                        if (string.IsNullOrWhiteSpace(rule.Category)) rule.Category = "自定义";
                    }
                    if (cfg.BindDelaySeconds < 0) cfg.BindDelaySeconds = 0;
                    if (cfg.BindDelaySeconds > 30) cfg.BindDelaySeconds = 30;
                    return cfg;
                }
            }
            catch (FileNotFoundException) { return CreateDefault(); }
            catch (DirectoryNotFoundException) { return CreateDefault(); }
            catch (Exception error)
            {
                AppConfig fallback = CreateDefault();
                fallback.LoadFailed = true;
                string backup = TryBackup(path, bytes);
                fallback.LoadWarning = "config.json 加载失败（" + error.Message + "）。" +
                    (backup == null ? "未能备份，原文件未改动。" : "原文件已备份为 " + Path.GetFileName(backup) + "。") +
                    "本次使用默认设置并暂停保存，请检查原文件后重启。";
                return fallback;
            }
        }

        private static string TryBackup(string path, byte[] bytes)
        {
            try
            {
                string backup = path + ".bak";
                if (File.Exists(backup)) backup += "." + DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff");
                // 优先保存解析失败的原始字节。读取失败时尝试复制，不覆盖已有备份。
                if (bytes == null)
                    File.Copy(path, backup, false);
                else
                {
                    using (FileStream stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                }
                return backup;
            }
            catch (Exception) { return null; }
        }

        internal static bool ValidProcessName(string name)
        {
            string normalized = AntiCheatGuard.NormalizeProcessName(name);
            return !string.IsNullOrWhiteSpace(normalized) && normalized != "." && normalized != ".."
                && normalized.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        public bool Save(string path)
        {
            if (LoadFailed) return false;
            string tmpPath = null;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppConfig));
                byte[] jsonBytes;
                using (MemoryStream ms = new MemoryStream())
                {
                    serializer.WriteObject(ms, this);
                    jsonBytes = ms.ToArray();
                }

                string raw = Encoding.UTF8.GetString(jsonBytes);
                string pretty = PrettyFormatJson(raw);

                // 同目录替换，写入失败仍保留上次保存的配置。
                tmpPath = path + ".tmp." + Guid.NewGuid().ToString("N");
                using (FileStream stream = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(pretty);
                    writer.Flush();
                    stream.Flush(true);
                }
                if (File.Exists(path))
                {
                    File.Replace(tmpPath, path, null);
                }
                else
                {
                    File.Move(tmpPath, path);
                }
                tmpPath = null;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (tmpPath != null)
                {
                    try { File.Delete(tmpPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static string PrettyFormatJson(string json)
        {
            StringBuilder sb = new StringBuilder(json.Length * 2);
            int indent = 0;
            bool inString = false;
            bool escaped = false;

            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (escaped)
                {
                    sb.Append(ch);
                    escaped = false;
                    continue;
                }
                if (ch == '\\' && inString)
                {
                    sb.Append(ch);
                    escaped = true;
                    continue;
                }
                if (ch == '"')
                {
                    inString = !inString;
                    sb.Append(ch);
                    continue;
                }
                if (inString)
                {
                    sb.Append(ch);
                    continue;
                }

                if (ch == '{' || ch == '[')
                {
                    sb.Append(ch);
                    sb.Append(Environment.NewLine);
                    indent++;
                    sb.Append(' ', indent * 2);
                }
                else if (ch == '}' || ch == ']')
                {
                    sb.Append(Environment.NewLine);
                    indent = Math.Max(0, indent - 1);
                    sb.Append(' ', indent * 2);
                    sb.Append(ch);
                }
                else if (ch == ',')
                {
                    sb.Append(ch);
                    sb.Append(Environment.NewLine);
                    sb.Append(' ', indent * 2);
                }
                else if (ch == ':')
                {
                    sb.Append(": ");
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }
    }
}
