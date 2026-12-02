namespace PipingRouter.Dashboard.Services;

/// <summary>
/// 資料夾位置與檔案清單：samples/scenes、samples/results、config。
/// 只接受清單裡出現過的檔名（避免以「../」之類的名稱讀到資料夾外的檔案）。
/// </summary>
public sealed class DataCatalog
{
    public const string SolutionFileName = "PipingAutoRouter.sln";

    public string Root { get; }

    private DataCatalog(string root) => Root = root;

    public string ScenesDir => Path.Combine(Root, "samples", "scenes");
    public string ResultsDir => Path.Combine(Root, "samples", "results");
    public string ConfigDir => Path.Combine(Root, "config");

    /// <summary>samples/scenes 是否存在（不存在時頁面顯示設定提示）。</summary>
    public bool HasScenes => Directory.Exists(ScenesDir);

    /// <summary>
    /// DataRoot 有設定時用它（相對路徑以 contentRoot 為基準）；空字串時從 contentRoot、再從 baseDir 往上找 sln。
    /// 都找不到就用 contentRoot（頁面會提示找不到場景資料夾）。
    /// </summary>
    public static DataCatalog Resolve(string? configured, string contentRoot, string baseDir)
    {
        if (!string.IsNullOrWhiteSpace(configured))
            return new DataCatalog(Path.GetFullPath(Path.Combine(contentRoot, configured)));
        return new DataCatalog(FindSolutionDir(contentRoot) ?? FindSolutionDir(baseDir) ?? contentRoot);
    }

    private static string? FindSolutionDir(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, SolutionFileName))) return dir.FullName;
        return null;
    }

    public IReadOnlyList<string> SceneFiles() => List(ScenesDir);
    public IReadOnlyList<string> ResultFiles() => List(ResultsDir);

    /// <summary>config 資料夾內檔名含 keyword（例如 "rules"、"routing"）的 JSON 檔。</summary>
    public IReadOnlyList<string> ConfigFiles(string keyword) =>
        List(ConfigDir).Where(f => f.Contains(keyword, StringComparison.Ordinal)).ToList();

    public string? ScenePath(string fileName) => PathIn(ScenesDir, fileName);
    public string? ResultPath(string fileName) => PathIn(ResultsDir, fileName);
    public string? ConfigPath(string fileName) => PathIn(ConfigDir, fileName);

    private static string? PathIn(string dir, string fileName) =>
        List(dir).Contains(fileName, StringComparer.Ordinal) ? Path.Combine(dir, fileName) : null;

    private static IReadOnlyList<string> List(string dir) =>
        Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.json")
                .Select(p => Path.GetFileName(p))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList()
            : Array.Empty<string>();
}
