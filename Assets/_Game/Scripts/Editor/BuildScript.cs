// ============================================================
// BuildScript.cs — M10-D3 Release 构建入口
// ------------------------------------------------------------
// 【做什么】用 EditorBuildSettings 里已启用的场景，打 Windows 64 位 Release 包
// 【输出】Builds/Windows/SuperSmashLike.exe + Builds/build_report.json（结果/体积/耗时/错误数）
// 【用法】菜单 Tools/SuperSmashLike/50. Build Windows (M10-D3)
//         或 MCP / -executeMethod 调 BuildScript.BuildWindows()
// 【注意】编辑器打开时无法另起 batchmode 构建（工程锁），所以入口放在编辑器内执行
// ============================================================
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SuperSmashLike.EditorTools
{
    public static class BuildScript
    {
        private const string OutputDir = "Builds/Windows";
        private const string ExeName = "SuperSmashLike.exe";
        private const string ReportPath = "Builds/build_report.json";

        [MenuItem("Tools/SuperSmashLike/50. Build Windows (M10-D3)")]
        public static void BuildWindowsMenu() => BuildWindows();

        // 【做什么】可被 MCP / -executeMethod 调用的构建入口
        public static string BuildWindows()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "跳过：Play Mode 中不构建";

            string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0)
            {
                Debug.LogError("[BuildScript] EditorBuildSettings 没有启用任何场景");
                return "失败：没有启用场景";
            }

            Directory.CreateDirectory(OutputDir);
            string outPath = Path.Combine(OutputDir, ExeName);
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,     // Release：不带 Development/Profiler
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();
            BuildReport report = BuildPipeline.BuildPlayer(options);
            sw.Stop();

            BuildSummary summary = report.summary;
            string json = "{\"result\":\"" + summary.result + "\""
                          + ",\"sizeMB\":" + (summary.totalSize / 1048576.0).ToString("F1")
                          + ",\"seconds\":" + sw.Elapsed.TotalSeconds.ToString("F1")
                          + ",\"errors\":" + summary.totalErrors
                          + ",\"warnings\":" + summary.totalWarnings
                          + ",\"output\":\"" + outPath.Replace("\\", "/") + "\""
                          + ",\"scenes\":[" + string.Join(",", scenes.Select(s => "\"" + s.Replace("\\", "/") + "\"")) + "]}";

            Directory.CreateDirectory("Builds");
            File.WriteAllText(ReportPath, json);

            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log("[BuildScript] 构建成功 " + json);
                return "成功 " + json;
            }

            Debug.LogError("[BuildScript] 构建失败 " + json);
            return "失败 " + json;
        }
    }
}
