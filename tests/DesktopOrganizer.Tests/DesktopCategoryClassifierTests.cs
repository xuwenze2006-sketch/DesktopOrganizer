using System.IO;
using System.IO.Enumeration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopCategoryClassifierTests
{
    [TestMethod]
    public void ClassifyShellNamespace_ReturnsStableSystemCategory()
    {
        DesktopCategoryDefinition category = DesktopCategoryClassifier.ClassifyShellNamespace();

        Assert.AreEqual("system-items", category.Key);
        Assert.AreEqual("系统项目", category.DisplayName);
    }

    [TestMethod]
    [DataRow("shortcut.lnk", "shortcuts")]
    [DataRow("document.DOCX", "documents")]
    [DataRow("budget.xlsx", "spreadsheets")]
    [DataRow("slides.pptx", "presentations")]
    [DataRow("photo.png", "images")]
    [DataRow("movie.mkv", "videos")]
    [DataRow("music.flac", "audio")]
    [DataRow("archive.7z", "archives")]
    [DataRow("setup.msix", "applications")]
    [DataRow("source.cs", "code")]
    [DataRow("records.sqlite", "data")]
    [DataRow("model.blend", "design")]
    [DataRow("book.epub", "ebooks")]
    [DataRow("font.woff2", "fonts")]
    [DataRow("disk.vhdx", "disk-images")]
    [DataRow("unknown.custom-extension", "other")]
    public void Classify_FileExtension_ReturnsExpectedCategory(string fileName, string expectedKey)
    {
        string path = Path.Combine(Path.GetTempPath(), fileName);

        DesktopCategoryDefinition category = DesktopCategoryClassifier.Classify(path);

        Assert.AreEqual(expectedKey, category.Key);
    }

    [TestMethod]
    public void Classify_DirectoryWithProjectMarker_ReturnsDevelopmentProjects()
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "package.json"), "{}");

        DesktopCategoryDefinition category = DesktopCategoryClassifier.Classify(directory.Path);

        Assert.AreEqual("development-projects", category.Key);
    }

    [TestMethod]
    public void Classify_DirectoryWithGitFolder_ReturnsDevelopmentProjects()
    {
        using var directory = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(directory.Path, ".git"));

        DesktopCategoryDefinition category = DesktopCategoryClassifier.Classify(directory.Path);

        Assert.AreEqual("development-projects", category.Key);
    }

    [TestMethod]
    public void Classify_OrdinaryDirectory_ReturnsFolders()
    {
        using var directory = new TemporaryDirectory();

        DesktopCategoryDefinition category = DesktopCategoryClassifier.Classify(directory.Path);

        Assert.AreEqual("folders", category.Key);
    }

    [TestMethod]
    public void ClassifyWithReliability_OrdinaryDirectory_IsReliable()
    {
        using var directory = new TemporaryDirectory();

        DesktopCategoryClassification classification =
            DesktopCategoryClassifier.ClassifyWithReliability(directory.Path);

        Assert.AreEqual("folders", classification.Category.Key);
        Assert.IsTrue(classification.IsReliable);
    }

    [TestMethod]
    public void ClassifyWithReliability_MissingPath_IsUnreliable()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");

        DesktopCategoryClassification classification =
            DesktopCategoryClassifier.ClassifyWithReliability(path);

        Assert.AreEqual("documents", classification.Category.Key);
        Assert.IsFalse(classification.IsReliable);
    }

    [TestMethod]
    public void ClassifyDirectory_WhenMarkerEnumerationFails_IsUnreliable()
    {
        using var directory = new TemporaryDirectory();

        DesktopCategoryClassification classification =
            DesktopCategoryClassifier.ClassifyDirectory(
                directory.Path,
                _ => throw new IOException("simulated marker scan failure"));

        Assert.AreEqual("folders", classification.Category.Key);
        Assert.IsFalse(classification.IsReliable);
    }

    [TestMethod]
    public void ClassifyDirectory_OrdinaryFolderEnumeratesOnlyOnce()
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "ordinary.txt"), "ordinary");
        var requests = new List<string>();
        DesktopCategoryClassification classification = DesktopCategoryClassifier.ClassifyDirectory(
            directory.Path, pattern =>
            {
                requests.Add(pattern);
                return Directory.EnumerateFileSystemEntries(directory.Path, pattern, SearchOption.TopDirectoryOnly);
            });

        Assert.AreEqual("folders", classification.Category.Key);
        Assert.IsTrue(classification.IsReliable);
        CollectionAssert.AreEqual(new[] { "*" }, requests,
            "普通目录不应为八种项目扩展名重复打开并遍历。");
    }

    [TestMethod]
    [DataRow("project.sln", false)]
    [DataRow("PROJECT.SLN", true)]
    [DataRow(".sln", false)]
    [DataRow("a.b.sln", false)]
    [DataRow("project.slnx", false)]
    [DataRow("project.csproj", false)]
    [DataRow("project.fsproj", false)]
    [DataRow("project.vbproj", false)]
    [DataRow("project.vcxproj", false)]
    [DataRow("project.xcodeproj", true)]
    [DataRow("PROJECT.XCODEPROJ", true)]
    [DataRow("project.code-workspace", false)]
    public void ClassifyWithReliability_RecognizesPatternMarkers(string name, bool isDirectory)
    {
        using var directory = new TemporaryDirectory();
        string marker = Path.Combine(directory.Path, name);
        if (isDirectory) Directory.CreateDirectory(marker);
        else File.WriteAllText(marker, "project");

        DesktopCategoryClassification classification = DesktopCategoryClassifier.ClassifyWithReliability(directory.Path);

        Assert.AreEqual("development-projects", classification.Category.Key);
        Assert.IsTrue(classification.IsReliable);
    }

    [TestMethod]
    [DataRow("project.sln.bak")]
    [DataRow("project.slnx2")]
    [DataRow("project.csproj.old")]
    public void ClassifyWithReliability_DoesNotMatchSimilarSuffixesOrNestedMarkers(string name)
    {
        using var directory = new TemporaryDirectory();
        string root = Directory.CreateDirectory(Path.Combine(directory.Path, "parent.sln")).FullName;
        File.WriteAllText(Path.Combine(root, name), "ordinary");
        string nested = Directory.CreateDirectory(Path.Combine(root, "nested")).FullName;
        File.WriteAllText(Path.Combine(nested, "project.sln"), "nested only");

        DesktopCategoryClassification classification = DesktopCategoryClassifier.ClassifyWithReliability(root);

        Assert.AreEqual("folders", classification.Category.Key);
        Assert.IsTrue(classification.IsReliable);
    }

    [TestMethod]
    [DataRow("project.sln", true)]
    [DataRow("project.slnx", false)]
    [DataRow("project.csproj", false)]
    [DataRow("ordinary.txt", false)]
    public void ClassifyDirectory_PartialFailureOnlyTrustsFirstPattern(string name, bool reliable)
    {
        using var directory = new TemporaryDirectory();
        bool reachedEnd = false;
        DesktopCategoryClassification classification = DesktopCategoryClassifier.ClassifyDirectory(directory.Path,
            pattern => SimulatedEntries(pattern, [Path.Combine(directory.Path, name)], () => reachedEnd = true, failAtEnd: true));

        Assert.AreEqual(reliable ? "development-projects" : "folders", classification.Category.Key);
        Assert.AreEqual(reliable, classification.IsReliable);
        Assert.AreEqual(!reliable, reachedEnd, "首模式命中可提前返回；其他命中仍须观察后续读取失败。");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ClassifyDirectory_LowerPriorityMatchWaitsUnlessFirstPatternAppears(bool firstPatternAppears)
    {
        using var directory = new TemporaryDirectory();
        bool reachedEnd = false;
        string[] entries = firstPatternAppears
            ? [Path.Combine(directory.Path, "project.csproj"), Path.Combine(directory.Path, "project.sln")]
            : [Path.Combine(directory.Path, "project.csproj")];
        DesktopCategoryClassification classification = DesktopCategoryClassifier.ClassifyDirectory(directory.Path,
            pattern => SimulatedEntries(pattern, entries, () => reachedEnd = true, failAtEnd: firstPatternAppears));

        Assert.AreEqual("development-projects", classification.Category.Key);
        Assert.IsTrue(classification.IsReliable);
        Assert.AreEqual(!firstPatternAppears, reachedEnd);
    }

    [TestMethod]
    [DataRow("package.json", false)]
    [DataRow(".git", true)]
    [DataRow(".svn", true)]
    public void ClassifyDirectory_DirectMarkersDoNotEnumerate(string name, bool isDirectory)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, name);
        if (isDirectory) Directory.CreateDirectory(path);
        else File.WriteAllText(path, "marker");
        int requests = 0;
        DesktopCategoryClassification classification = DesktopCategoryClassifier.ClassifyDirectory(directory.Path, _ =>
        {
            requests++;
            return [];
        });

        Assert.AreEqual("development-projects", classification.Category.Key);
        Assert.IsTrue(classification.IsReliable);
        Assert.AreEqual(0, requests);
    }

    private static IEnumerable<string> SimulatedEntries(string pattern, IEnumerable<string> entries,
        Action reachedEnd, bool failAtEnd)
    {
        string expression = FileSystemName.TranslateWin32Expression(pattern);
        foreach (string entry in entries)
            if (FileSystemName.MatchesWin32Expression(expression, Path.GetFileName(entry.AsSpan()), ignoreCase: true))
                yield return entry;
        reachedEnd();
        if (failAtEnd) throw new IOException("simulated partial enumeration failure");
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "DesktopOrganizer.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // 测试清理失败不应掩盖分类断言结果。
            }
            catch (UnauthorizedAccessException)
            {
                // 杀毒软件短暂占用测试目录时交由系统临时目录后续清理。
            }
        }
    }
}
