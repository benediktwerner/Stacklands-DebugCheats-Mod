using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DebugCheats
{
    /// <summary>
    /// 游戏自带的 F1 调试面板里，一部分文字（分组标题 Toggles/Actions/Scenarios、页签、个别按钮）
    /// 是直接烘在 prefab 上的，既不经过 SokLoc 词表，也不会在运行时再赋值一次。
    ///
    /// 现在的做法：
    ///   1. 词表只有中英两栏：debug_i18n.tsv 的 key（英文原文）→ Chinese (Simplified)（中文）；
    ///      启动时看 SokLoc.instance.CurrentLanguage，是中文（简/繁都算）就用中文列，否则保持英文原文；
    ///   2. 切语言后自动重载（比对 _loadedLanguage）；
    ///   3. 找不到 debug_i18n.tsv 时退回内置简体中文表（保证老版本目录也能用）；
    ///   4. 面板初始化 / 切页签 / 每帧刷新时扫一遍文本组件，同时拦截 TMP 与 uGUI 的 set_text。
    /// 词表里能覆盖的那部分（label_debug_*）见 localization.tsv。
    /// </summary>
    internal static class DebugTextTranslator
    {
        /// <summary>当前生效的词典（按语言载入）。</summary>
        private static Dictionary<string, string> Map = BuiltinSimplifiedChinese();

        private static string _loadedLanguage;
        private static bool _fileMissingLogged;

        /// <summary>内置简体中文表：debug_i18n.tsv 缺失时的兜底。</summary>
        private static Dictionary<string, string> BuiltinSimplifiedChinese()
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                // 页签
                { "General", "常规" },
                { "Cards", "卡牌" },
                { "Cutscenes", "过场" },
                { "Shortcuts", "快捷键" },
                { "Status effects", "状态效果" },
                { "Saves", "存档" },
                { "Presets", "预设" },

                // 分组标题
                { "Toggles", "开关" },
                { "Actions", "操作" },
                { "Scenarios", "场景" },
            };
        }

        private static string TablePath()
        {
            string dir = Plugin.ModDirectory;
            if (string.IsNullOrEmpty(dir))
            {
                return null;
            }

            return System.IO.Path.Combine(dir, "debug_i18n.tsv");
        }

        /// <summary>当前游戏语言是不是中文（简体 / 繁体走同一套中文）。</summary>
        private static bool IsChinese(string language)
        {
            return !string.IsNullOrEmpty(language)
                   && language.IndexOf("chinese", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>按当前游戏语言载入词表；语言变了就重新载入。</summary>
        private static void EnsureTable()
        {
            string language = "Chinese (Simplified)";
            try
            {
                if (SokLoc.instance != null && !string.IsNullOrEmpty(SokLoc.instance.CurrentLanguage))
                {
                    language = SokLoc.instance.CurrentLanguage;
                }
            }
            catch
            {
                // SokLoc 还没初始化时保持默认
            }

            if (string.Equals(_loadedLanguage, language, StringComparison.Ordinal))
            {
                return;
            }

            _loadedLanguage = language;

            // 词表只有中英两栏：非中文一律保持英文原文
            if (!IsChinese(language))
            {
                Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                UnityEngine.Debug.Log($"[DebugCheats] 当前语言 {language}：词表只有中英两栏，调试面板保持原文");
                return;
            }

            Map = BuiltinSimplifiedChinese();

            string path = TablePath();
            if (path == null || !System.IO.File.Exists(path))
            {
                if (!_fileMissingLogged)
                {
                    _fileMissingLogged = true;
                    UnityEngine.Debug.LogWarning($"[DebugCheats] 未找到词表 {path}，退回内置简体中文表");
                }

                return;
            }

            try
            {
                string[] lines = System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8);
                if (lines.Length == 0)
                {
                    return;
                }

                string[] header = lines[0].Split('\t');
                int column = header.Length > 1 ? 1 : -1;
                for (int i = 1; i < header.Length; i++)
                {
                    if (header[i].Trim().IndexOf("chinese", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        column = i;
                        break;
                    }
                }

                if (column < 0)
                {
                    // 表里没有中文列：整张表留空，所有文本保持原文
                    Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    UnityEngine.Debug.LogWarning("[DebugCheats] 词表里没有中文列，调试面板保持原文");
                    return;
                }

                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] cells = lines[i].Split('\t');
                    if (cells.Length <= column)
                    {
                        continue;
                    }

                    string key = cells[0].Trim();
                    string value = cells[column];
                    if (key.Length == 0 || string.IsNullOrEmpty(value))
                    {
                        continue;
                    }

                    if (string.Equals(key, value, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    map[key] = value;
                }

                Map = map;
                UnityEngine.Debug.Log($"[DebugCheats] 调试面板词表已载入：{language}，{map.Count} 条（中英两栏）");
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[DebugCheats] 词表载入失败：" + e.Message);
            }
        }

        private static void Translate(ref string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            EnsureTable();
            if (Map.Count == 0)
            {
                return;
            }

            if (Map.TryGetValue(value, out string translated))
            {
                value = translated;
            }
        }

        /// <summary>把 root 下所有文本组件里命中词典的原文替换掉。</summary>
        internal static void Sweep(GameObject root)
        {
            if (root == null)
            {
                return;
            }

            EnsureTable();
            if (Map.Count == 0)
            {
                return;
            }

            int scanned = 0;
            int replaced = 0;

            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (text == null)
                {
                    continue;
                }

                scanned++;
                string current = text.text;
                if (!string.IsNullOrEmpty(current) && Map.TryGetValue(current, out string translated))
                {
                    text.text = translated;
                    replaced++;
                }
            }

            foreach (Text text in root.GetComponentsInChildren<Text>(true))
            {
                if (text == null)
                {
                    continue;
                }

                scanned++;
                string current = text.text;
                if (!string.IsNullOrEmpty(current) && Map.TryGetValue(current, out string translated))
                {
                    text.text = translated;
                    replaced++;
                }
            }

            if (replaced > 0)
            {
                UnityEngine.Debug.Log($"[DebugCheats] 调试面板文本扫描：{scanned} 个文本组件，替换 {replaced} 条");
            }
        }

        [HarmonyPatch(typeof(TMP_Text), "set_text")]
        private static class TmpTextPatch
        {
            private static void Prefix(ref string value)
            {
                Translate(ref value);
            }
        }

        [HarmonyPatch(typeof(Text), "set_text")]
        private static class UguiTextPatch
        {
            private static void Prefix(ref string value)
            {
                Translate(ref value);
            }
        }

        // TMP 的优化路径：SetText(...) 不经过 text 属性的 setter，必须单独拦。
        // 注意：TMP_Text 没有 SetText(string) 单参重载，参数名是 sourceText，不能写成 value。
        [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.SetText), new[] { typeof(string), typeof(bool) })]
        private static class TmpSetTextPatch
        {
            private static void Prefix(ref string sourceText)
            {
                Translate(ref sourceText);
            }
        }

        [HarmonyPatch(typeof(DebugScreen), nameof(DebugScreen.InitializeDebugScreen))]
        private static class InitPatch
        {
            private static void Postfix(DebugScreen __instance)
            {
                SweepRoot(__instance);
                SweepAll();
            }
        }

        [HarmonyPatch(typeof(DebugScreen), nameof(DebugScreen.SwitchTab))]
        private static class SwitchTabPatch
        {
            private static void Postfix(DebugScreen __instance)
            {
                SweepRoot(__instance);
                SweepAll();
            }
        }

        [HarmonyPatch(typeof(DebugScreen), nameof(DebugScreen.Start))]
        private static class StartPatch
        {
            private static void Postfix(DebugScreen __instance)
            {
                SweepRoot(__instance);
                SweepAll();
            }
        }

        // 面板上有一部分文字（页签 CUTSCENES / SAVES、Unlock base game ideas 等）是直接烘在 prefab 上的，
        // 既没有 LocSetter 也没有词表 term，只会在实例化时写进 TMP，所以在这里周期性扫一遍兜底。
        [HarmonyPatch(typeof(DebugScreen), nameof(DebugScreen.Update))]
        private static class UpdatePatch
        {
            private static int _lastSweepFrame = -1000;

            private static void Postfix(DebugScreen __instance)
            {
                if (__instance == null || !__instance.gameObject.activeInHierarchy)
                {
                    return;
                }

                if (Time.frameCount - _lastSweepFrame < 20)
                {
                    return;
                }

                _lastSweepFrame = Time.frameCount;
                SweepRoot(__instance);
            }
        }

        /// <summary>面板内容不一定挂在 DebugScreen 自己身上，统一从 UI 根节点扫。</summary>
        private static void SweepRoot(DebugScreen screen)
        {
            if (screen == null)
            {
                return;
            }

            Transform root = screen.transform.root;
            Sweep(root != null ? root.gameObject : screen.gameObject);
        }

        /// <summary>兜底：直接扫场景里所有文本对象（页签切换、面板初始化时用一次）。</summary>
        internal static void SweepAll()
        {
            EnsureTable();
            if (Map.Count == 0)
            {
                return;
            }

            int replaced = 0;

            foreach (TMP_Text text in Resources.FindObjectsOfTypeAll<TMP_Text>())
            {
                if (text == null)
                {
                    continue;
                }

                string current = text.text;
                if (!string.IsNullOrEmpty(current) && Map.TryGetValue(current, out string translated))
                {
                    text.text = translated;
                    replaced++;
                }
            }

            foreach (Text text in Resources.FindObjectsOfTypeAll<Text>())
            {
                if (text == null)
                {
                    continue;
                }

                string current = text.text;
                if (!string.IsNullOrEmpty(current) && Map.TryGetValue(current, out string translated))
                {
                    text.text = translated;
                    replaced++;
                }
            }

            if (replaced > 0)
            {
                UnityEngine.Debug.Log($"[DebugCheats] 全量扫描替换 {replaced} 条文本");
            }
        }
    }
}
