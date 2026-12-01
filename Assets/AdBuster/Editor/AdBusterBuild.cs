#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AdBuster
{
    /// <summary>
    /// GitHub Pages でそのまま遊べる Web 版を書き出すメニュー。
    /// GitHub Pages は圧縮ファイル用の設定ができないので、Brotli で圧縮しつつ
    /// ブラウザ側で展開する「Decompression Fallback」を使う（どこに置いても動く）。
    /// 書き出し先：プロジェクト直下の Build/WebGL
    /// </summary>
    public static class AdBusterBuild
    {
        const string ScenePath = "Assets/AdBuster/Scenes/AdBuster.unity";

        [MenuItem("AdBuster/Build Web (GitHub Pages)")]
        public static void BuildWeb()
        {
            if (!File.Exists(ScenePath))
            {
                EditorUtility.DisplayDialog("AdBuster", "先に AdBuster/Setup Scene を実行してください。", "OK");
                return;
            }

            PlayerSettings.productName = "広告を消せ！";
            PlayerSettings.companyName = "chirashigirl";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = true;
            // ファイルを小さく：使わないコードを削り、サイズ優先でコンパイル
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Medium);
            PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.runInBackground = false;

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string outDir = Path.Combine(projectRoot, "Build", "WebGL");
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = outDir,
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result == BuildResult.Succeeded)
            {
                // GitHub Pages が Unity のファイルをそのまま配れるように
                File.WriteAllText(Path.Combine(outDir, ".nojekyll"), "");
                Debug.Log($"[AdBuster] Web版を書き出しました：{outDir}（{report.summary.totalSize / 1024 / 1024} MB）");
                EditorUtility.RevealInFinder(outDir);
            }
            else
            {
                Debug.LogError($"[AdBuster] 書き出しに失敗しました：{report.summary.result}（エラー {report.summary.totalErrors} 件）");
            }
        }
    }
}
#endif
