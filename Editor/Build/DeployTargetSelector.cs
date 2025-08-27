using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace Clain.Unity.Editor.Build
{
    public static class DeployTargetSelector
    {
        [SettingsProvider]
        public static SettingsProvider CreateProvider()
        {
            return new SettingsProvider("Project/Build & Deploy", SettingsScope.Project)
            {
                guiHandler = _ => OnGUI(),
                label = "Build & Deploy"
            };
        }

        [MenuItem("Build/Deploy: Select Target")]
        public static void ShowWindowFromMenu()
        {
            SettingsService.OpenProjectSettings("Project/Build & Deploy");
        }

        static string _cfgPathCache;
        static string _publishDirCache; // ★ 追加

        static void OnGUI()
        {
            // 設定ファイルパス
            var cfgPath = EditorPrefs.GetString(BuildAndDeployGeneric.EditorPrefConfigPathKey, "Assets/DeployTargets.json");
            _cfgPathCache ??= cfgPath;

            EditorGUILayout.LabelField("Deploy Config (JSON)", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            _cfgPathCache = EditorGUILayout.TextField(_cfgPathCache);
            if (GUILayout.Button("Browse", GUILayout.Width(80)))
            {
                var p = EditorUtility.OpenFilePanel("Select DeployTargets.json", Application.dataPath, "json");
                if (!string.IsNullOrEmpty(p))
                {
                    _cfgPathCache = ToProjectRelativeIfInside(p);
                }
            }
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("Use This Config"))
            {
                EditorPrefs.SetString(BuildAndDeployGeneric.EditorPrefConfigPathKey, _cfgPathCache);
            }

            EditorGUILayout.Space(8);

            // 設定読み込み
            DeployConfig cfg = null;
            try
            {
                var text = File.ReadAllText(FromProjectRelative(_cfgPathCache));
                cfg = JsonUtility.FromJson<DeployConfig>(text);
            }
            catch { /* 後で警告 */ }

            if (cfg == null || cfg.targets == null || cfg.targets.Count == 0)
            {
                EditorGUILayout.HelpBox("Config not found or targets empty. Check the JSON path.", MessageType.Warning);
                return;
            }

            // ★ PublishDir のUI
            EditorGUILayout.LabelField("Publish Directory", EditorStyles.boldLabel);
            var currentOverride = EditorPrefs.GetString(BuildAndDeployGeneric.EditorPrefPublishDirOverrideKey, null);
            var effective = string.IsNullOrEmpty(currentOverride) ? cfg.publishDir : currentOverride;
            _publishDirCache ??= effective;

            EditorGUILayout.BeginHorizontal();
            _publishDirCache = EditorGUILayout.TextField("Path", _publishDirCache);
            if (GUILayout.Button("Browse", GUILayout.Width(80)))
            {
                var abs = EditorUtility.OpenFolderPanel("Select Publish Directory", GetProjectRoot(), "");
                if (!string.IsNullOrEmpty(abs))
                {
                    _publishDirCache = ToProjectRelative(abs); // プロジェクト相対に
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Override (This Project)")) // ★ EditorPrefs 上書き
            {
                EditorPrefs.SetString(BuildAndDeployGeneric.EditorPrefPublishDirOverrideKey, _publishDirCache);
            }
            if (GUILayout.Button("Clear Override")) // ★ 上書き解除
            {
                EditorPrefs.DeleteKey(BuildAndDeployGeneric.EditorPrefPublishDirOverrideKey);
                _publishDirCache = cfg.publishDir;
            }
            if (GUILayout.Button("Save into JSON")) // ★ JSONへ保存
            {
                cfg.publishDir = _publishDirCache;
                var json = JsonUtility.ToJson(cfg, true);
                File.WriteAllText(FromProjectRelative(_cfgPathCache), json);
                AssetDatabase.Refresh();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.HelpBox($"Effective PublishDir: {BuildAndDeployGeneric.ResolvePublishDir(cfg)}", MessageType.Info);

            EditorGUILayout.Space(8);

            // ターゲット選択
            var names = cfg.targets.Select(t => t.name).ToArray();
            var current = EditorPrefs.GetString(BuildAndDeployGeneric.EditorPrefTargetKey,
                           string.IsNullOrEmpty(cfg.defaultTarget) ? names[0] : cfg.defaultTarget);
            var index = Mathf.Max(0, Array.IndexOf(names, current));

            EditorGUILayout.LabelField("Deploy Target", EditorStyles.boldLabel);
            var newIndex = EditorGUILayout.Popup("Target", index, names);
            if (newIndex != index)
            {
                EditorPrefs.SetString(BuildAndDeployGeneric.EditorPrefTargetKey, names[newIndex]);
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Build Options", EditorStyles.boldLabel);

            // ★ スキップトグル
            bool skip = EditorPrefs.GetBool(BuildAndDeployGeneric.EditorPrefSkipBuildKey, false);
            bool newSkip = EditorGUILayout.ToggleLeft("Skip Build if output (index.html) exists", skip);
            if (newSkip != skip) EditorPrefs.SetBool(BuildAndDeployGeneric.EditorPrefSkipBuildKey, newSkip);

            // ★ 任意：出力クリーン（壊れた成果物で詰まるのを避ける）
            if (GUILayout.Button("Clean Publish Directory"))
            {
                var effectiveDir = BuildAndDeployGeneric.ResolvePublishDir(cfg);
                try
                {
                    if (Directory.Exists(effectiveDir)) Directory.Delete(effectiveDir, true);
                    AssetDatabase.Refresh();
                    UnityEngine.Debug.Log($"Cleaned: {effectiveDir}");
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"Clean failed: {ex.Message}");
                }
            }


            EditorGUILayout.Space(8);
            if (GUILayout.Button("Build & Deploy (Selected Target)", GUILayout.Height(28)))
            {
                BuildAndDeployGeneric.BuildAndDeployWithTarget(names[newIndex]);
            }
        }

        // --- Path helpers ---
        static string GetProjectRoot() => Directory.GetParent(Application.dataPath).FullName.Replace("\\", "/");

        static string ToProjectRelativeIfInside(string abs)
        {
            var root = GetProjectRoot();
            var norm = abs.Replace("\\", "/");
            if (norm.StartsWith(root)) return norm.Substring(root.Length + 1);
            return norm; // プロジェクト外なら絶対パスのまま
        }

        static string ToProjectRelative(string abs)
        {
            var root = GetProjectRoot();
            var norm = abs.Replace("\\", "/");
            if (norm.StartsWith(root)) return norm.Substring(root.Length + 1);
            return norm;
        }

        static string FromProjectRelative(string p)
        {
            if (Path.IsPathRooted(p)) return p;
            return Path.Combine(GetProjectRoot(), p).Replace("\\", "/");
        }
    }
}
