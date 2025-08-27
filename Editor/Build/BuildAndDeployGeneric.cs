using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using System.Text;
namespace Clain.Unity.Editor.Build
{
    public static class BuildAndDeployGeneric
    {
        public const string EditorPrefTargetKey = "UNITY_DEPLOY_TARGET";
        public const string EditorPrefConfigPathKey = "UNITY_DEPLOY_CONFIG_PATH";
        public const string EditorPrefPublishDirOverrideKey = "UNITY_PUBLISH_DIR_OVERRIDE";
        public const string EditorPrefSkipBuildKey = "UNITY_SKIP_BUILD_IF_EXISTS";
        const string DefaultConfigPath = "Assets/DeployTargets.json";

        public static void BuildAndDeployWithTarget(string targetName)
        {
            EditorPrefs.SetString(EditorPrefTargetKey, targetName);
            BuildAndDeploy();
        }

        [MenuItem("Build/Build & Deploy (Selected Target)")]
        public static void BuildAndDeploy()
        {
            var (cfg, target) = ResolveConfigAndTarget();
            var publishDir = ResolvePublishDir(cfg);
            Directory.CreateDirectory(publishDir);

            // スキップ判定
            bool skip = EditorPrefs.GetBool(EditorPrefSkipBuildKey, false);
            bool hasBuilt = File.Exists(Path.Combine(publishDir, "index.html"));

            if (!(skip && hasBuilt))
            {
                var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
                var opts = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = publishDir,
                    target = BuildTarget.WebGL,
                    options = BuildOptions.None
                };
                var report = BuildPipeline.BuildPlayer(opts);
                if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                    throw new Exception("Build failed.");
            }
            else
            {
                UnityEngine.Debug.Log($"Skip build: reuse existing output → {publishDir}");
            }

            var publishAbs = Path.GetFullPath(publishDir);

            // ヘッダ刻印（任意だが毎回上書き推奨）
            if (!string.IsNullOrEmpty(target.headersTemplate))
            {
                var src = target.headersTemplate.Replace("\\", "/");
                if (!File.Exists(src)) throw new Exception($"headersTemplate not found: {src}");
                File.Copy(src, Path.Combine(publishAbs, "_headers"), overwrite: true);
                UnityEngine.Debug.Log($"Copied _headers from template: {src}");
            }

            // ★ 置換 → envフラグ注入
            var args = ExpandPlaceholders(target.args ?? "", publishAbs);
            args = InjectEnvFlags(args, target.envFlags);
            UnityEngine.Debug.Log($"Build & Deploy Run ... target={target.name}  publishDir={publishDir} command:{target.command} args:{args}");

            Run(ResolveCommandPath(target.command), args, workDir: ProjectRoot());
            UnityEngine.Debug.Log($"Build & Deploy complete → target={target.name}  publishDir={publishDir} command:{target.command} args:{args}");
        }

        // --- ユーティリティ ---

        static string ExpandPlaceholders(string s, string publishAbs)
        {
            var projectRoot = ProjectRoot();
            string ExpandEnv(string name) => Environment.GetEnvironmentVariable(name) ?? "";

            // {ENV:NAME} を展開
            string ExpandEnvTokens(string input)
            {
                // 超軽量置換：{ENV:XXX} を探して展開
                // （正規表現でもOKだがここは簡潔に）
                int start;
                while ((start = input.IndexOf("{ENV:", StringComparison.Ordinal)) >= 0)
                {
                    int end = input.IndexOf("}", start + 5, StringComparison.Ordinal);
                    if (end < 0) break;
                    var key = input.Substring(start + 5, end - (start + 5));
                    var val = ExpandEnv(key);
                    input = input.Substring(0, start) + val + input.Substring(end + 1);
                }
                return input;
            }

            s = s.Replace("{PUBLISH_DIR}", publishAbs)
                 .Replace("{PROJECT_ROOT}", projectRoot);
            s = ExpandEnvTokens(s);
            return s;
        }

        static string InjectEnvFlags(string args, List<EnvFlag> flags)
        {
            if (flags == null || flags.Count == 0) return args;

            var pre = new StringBuilder();
            var post = new StringBuilder();

            foreach (var f in flags)
            {
                var value = FirstEnv(f.env);
                if (string.IsNullOrWhiteSpace(value))
                {
                    if (f.required) throw new Exception($"Required env not set: {string.Join("/", f.env ?? Array.Empty<string>())}");
                    continue; // 未設定ならスキップ
                }
                UnityEngine.Debug.Log($"env hit!");
                // unique: 既に同等のフラグが args に含まれていればスキップ
                if (f.unique && ContainsFlag(args, f.prefix))
                    continue;

                // スタイル（--flag value / --flag=value）
                var piece = f.style == "equals" ? $"{f.prefix.TrimEnd()}={QuoteIfNeeded(value)}"
                                                : $"{f.prefix}{QuoteIfNeeded(value)}";

                if (f.position == "append") post.Append(piece + " ");
                else pre.Append(piece + " ");
            }

            return $"{pre}{args} {post}".Trim();
        }

        static bool ContainsFlag(string args, string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return false;
            var key = prefix.Trim();
            return args.Contains(key + " ") || args.Contains(key + "=");
        }

        static string QuoteIfNeeded(string v)
        {
            if (string.IsNullOrEmpty(v)) return "\"\"";
            return v.Any(char.IsWhiteSpace) ? $"\"{v}\"" : v;
        }

        static string FirstEnv(string[] keys)
        {
            if (keys == null) return null;
            foreach (var k in keys)
            {
                var v = Environment.GetEnvironmentVariable(k);
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return null;
        }

        public static (DeployConfig cfg, DeployTarget target) ResolveConfigAndTarget()
        {
            var cfgPath = EditorPrefs.GetString(EditorPrefConfigPathKey, DefaultConfigPath);
            if (!File.Exists(cfgPath)) throw new Exception($"Deploy config not found: {cfgPath}");
            var cfgText = File.ReadAllText(cfgPath);
            var cfg = JsonUtility.FromJson<DeployConfig>(cfgText);
            if (cfg == null) throw new Exception("Failed to parse DeployTargets.json");

            string targetName =
                EditorPrefs.GetString(EditorPrefTargetKey, null) ??
                Environment.GetEnvironmentVariable("UNITY_DEPLOY_TARGET");
            if (string.IsNullOrEmpty(targetName))
                targetName = string.IsNullOrEmpty(cfg.defaultTarget) ? cfg.targets.FirstOrDefault()?.name : cfg.defaultTarget;

            var target = cfg.targets.FirstOrDefault(t => t.name == targetName);
            if (target == null) throw new Exception($"Deploy target not found: {targetName}");
            return (cfg, target);
        }

        public static string ResolvePublishDir(DeployConfig cfg)
        {
            var overrideDir = EditorPrefs.GetString(EditorPrefPublishDirOverrideKey, null);
            var dir = string.IsNullOrEmpty(overrideDir) ? cfg.publishDir : overrideDir;
            return string.IsNullOrEmpty(dir) ? "Builds/WebGL" : dir;
        }

        static string ResolveCommandPath(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return cmd;

            // すでにフルパス/相対パス指定なら触らない
            if (Path.IsPathRooted(cmd) || cmd.Contains("\\") || cmd.Contains("/"))
                return cmd;

            var lower = cmd.ToLowerInvariant();

            if (Application.platform == RuntimePlatform.WindowsEditor)
            {
                // --- npx の解決 ---
                if (lower == "npx" || lower == "npx.cmd")
                {
                    // 明示オーバーライド
                    var npxOv = Environment.GetEnvironmentVariable("NPX_CMD");
                    if (!string.IsNullOrEmpty(npxOv) && File.Exists(npxOv)) return npxOv;

                    // Roaming\AppData\npm\npx.cmd
                    var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    var npxRoam = Path.Combine(roaming, "npm", "npx.cmd");
                    if (File.Exists(npxRoam)) return npxRoam;

                    // Local\AppData\npm\npx.cmd（環境によってはこちら）
                    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var npxLocal = Path.Combine(local, "npm", "npx.cmd");
                    if (File.Exists(npxLocal)) return npxLocal;

                    return cmd; // PATH へ委ねる
                }

                // --- netlify の解決（既存強化：Local も見る）---
                if (lower == "netlify" || lower == "netlify.cmd" || lower.Contains("netlify"))
                {
                    var ov = Environment.GetEnvironmentVariable("NETLIFY_CMD");
                    if (!string.IsNullOrEmpty(ov) && File.Exists(ov)) return ov;

                    var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    var netlifyRoam = Path.Combine(roaming, "npm", "netlify.cmd");
                    if (File.Exists(netlifyRoam)) return netlifyRoam;

                    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var netlifyLocal = Path.Combine(local, "npm", "netlify.cmd");
                    if (File.Exists(netlifyLocal)) return netlifyLocal;

                    return cmd; // PATH へ委ねる
                }
            }

            // macOS/Linux は PATH に任せる（必要ならここで which 的探索を追加）
            return cmd;
        }


        static string ProjectRoot() => Directory.GetParent(Application.dataPath).FullName.Replace("\\", "/");

        static void Run(string fileName, string arguments, string workDir = null)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = workDir ?? ProjectRoot()
            };

            using var p = new Process { StartInfo = psi };
            p.Start();
            UnityEngine.Debug.Log(p.StandardOutput.ReadToEnd());
            var err = p.StandardError.ReadToEnd();
            if (!string.IsNullOrEmpty(err)) UnityEngine.Debug.LogWarning(err);
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception($"{fileName} failed: exit {p.ExitCode}");
        }
    }

}
