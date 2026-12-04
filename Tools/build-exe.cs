// Body for: unity command script eval_file --file <absolute path of this file>
// Schedules a release Windows build of the enabled scenes into ShareViewBuilds/latest beside the project folder and
// returns at once, because the build outlasts the CLI's wait; the result line goes to ShareViewBuilds/build-result.txt.
// Refuses while latest exists, so an earlier build and the logs next to it are never overwritten: rename it first.
// If the CLI prints nothing, look for the result file before calling again, since the call may have run.
// The build adds two entries to preloadedAssets in ProjectSettings.asset; restore that file with git after closing
// the editor.
var root = System.IO.Path.Combine(System.IO.Directory.GetParent(UnityEngine.Application.dataPath).Parent.FullName, "ShareViewBuilds");
var outDir = System.IO.Path.Combine(root, "latest");
var resultFile = System.IO.Path.Combine(root, "build-result.txt");
if (System.IO.Directory.Exists(outDir)) { return "refused: " + outDir + " exists; rename it first"; }
System.IO.Directory.CreateDirectory(root);
if (System.IO.File.Exists(resultFile)) { System.IO.File.Delete(resultFile); }
var scenes = System.Array.ConvertAll(System.Array.FindAll(UnityEditor.EditorBuildSettings.scenes, sc => sc.enabled), sc => sc.path);
UnityEditor.EditorApplication.delayCall += () =>
{
    var report = UnityEditor.BuildPipeline.BuildPlayer(new UnityEditor.BuildPlayerOptions
    {
        scenes = scenes,
        locationPathName = System.IO.Path.Combine(outDir, "ShareView.exe"),
        target = UnityEditor.BuildTarget.StandaloneWindows64,
        options = UnityEditor.BuildOptions.None
    });
    var sum = report.summary;
    System.IO.File.WriteAllText(resultFile, sum.result + " errors=" + sum.totalErrors + " warnings=" + sum.totalWarnings
        + " sizeMB=" + (sum.totalSize / 1048576) + " time=" + sum.totalTime + " path=" + outDir);
};
return "scheduled " + scenes.Length + " scene(s) to " + outDir;
