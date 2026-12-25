using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class LegacyLayoutMigrationTests
{
    [TestMethod]
    [DataRow("""{"version":19,"freeIcons":{},"snapToGrid":false}""", 19)]
    [DataRow("""{"version":19,"FreeIcons":{},"SnapToGrid":false}""", 19)]
    [DataRow("""{"FreeIcons":{},"SnapToGrid":false}""", 0)]
    public void LayoutHeader_MatchesCaseInsensitiveSettingsAndPreservesMissingVersion(string json, int version)
    {
        var loaded = LayoutJsonSerializer.Deserialize(json);
        Assert.AreEqual(version, loaded.SerializedVersion);
        Assert.AreEqual(version, loaded.Layout.Version);
        Assert.IsFalse(loaded.Layout.SnapToGrid);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("[]")]
    [DataRow("1")]
    public void NonObjectRoot_IsNotAcceptedAsEmptyLegacyLayout(string json)
    {
        Assert.ThrowsExactly<JsonException>(() => LayoutJsonSerializer.Deserialize(json));
    }

    [TestMethod]
    public void LegacyNamesMatchingLayoutProperties_PreserveEveryPosition()
    {
        const string json = """
            {"FreeIcons":{"X":10,"Y":20},"Version":{"X":30,"Y":40},
             "Groups":{"X":50,"Y":60},"a.txt":{"X":70,"Y":80}}
            """;

        LayoutDeserializationResult result = LayoutJsonSerializer.Deserialize(json);

        Assert.AreEqual(0, result.SerializedVersion);
        Assert.HasCount(4, result.Layout.FreeIcons);
        Assert.AreEqual(10d, result.Layout.FreeIcons["FreeIcons"].X);
        Assert.AreEqual(20d, result.Layout.FreeIcons["FreeIcons"].Y);
        Assert.AreEqual(30d, result.Layout.FreeIcons["Version"].X);
        Assert.AreEqual(60d, result.Layout.FreeIcons["Groups"].Y);
        Assert.AreEqual(70d, result.Layout.FreeIcons["a.txt"].X);
    }

    [TestMethod]
    public void CurrentLayout_WithCoordinateNames_RemainsCurrentFormat()
    {
        const string json = """
            {"Version":19,"SaveGeneration":8,"FreeIcons":{
              "X":{"X":10,"Y":20},"Y":{"X":30,"Y":40}}}
            """;

        LayoutDeserializationResult result = LayoutJsonSerializer.Deserialize(json);

        Assert.AreEqual(19, result.SerializedVersion);
        Assert.AreEqual(8L, result.Layout.SaveGeneration);
        Assert.HasCount(2, result.Layout.FreeIcons);
        Assert.AreEqual(10d, result.Layout.FreeIcons["X"].X);
        Assert.AreEqual(40d, result.Layout.FreeIcons["Y"].Y);
    }

    [TestMethod]
    [DataRow("{\"Version\":19,\"FreeIcons\":[]}")]
    [DataRow("{\"Version\":19,\"FreeIcons\":{\"X\":10,\"Y\":20}}")]
    public void InvalidCurrentLayout_IsNotAcceptedAsLegacy(string json)
    {
        Assert.ThrowsExactly<JsonException>(() => LayoutJsonSerializer.Deserialize(json));
    }
}
