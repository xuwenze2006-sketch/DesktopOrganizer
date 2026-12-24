using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetLibraryTestEnvironment
{
    private static TestRunArtifacts _run = null!;
    internal static string RunDirectory => _run.Root;

    [AssemblyInitialize]
    public static void Initialize(TestContext _)
    {
        // 默认窗口和故障测试也会写诊断，必须在任何诊断实例创建前统一隔离。
        _run = new TestRunArtifacts(Path.Combine(TestProjectFiles.Root, "artifacts", "test-runs"));
        AppDiagnostics.InitializeDefaultDirectory(RunDirectory);
        // 所有桌宠界面和动画测试共用独立空库，不能读取或改写用户实际的导入和隐藏偏好。
        DesktopPetLibrary.InitializeShared(new DesktopPetLibrary(RunDirectory));
    }

    [GlobalTestCleanup]
    public static void RecordOutcome(TestContext context) => _run.Record(context.CurrentTestOutcome);

    [AssemblyCleanup]
    public static void Finish()
    {
        if (_run is not null && !_run.TryClean())
            Console.Error.WriteLine($"Retained test files: {RunDirectory}");
    }

    internal static void SavePickerPreview(BitmapSource image, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_MATERIAL_QA_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(Path.Combine(directory, name));
        encoder.Save(output);
    }
}
