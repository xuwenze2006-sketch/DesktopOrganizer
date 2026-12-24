using System.Windows;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetChatBubblePlacementTests
{
    private static readonly Size Bubble = new(320, 172);

    [TestMethod]
    public void NegativeOriginAt150PercentPositionsWindowInPixelsAndTailInLocalDips()
    {
        var work = new Rect(-1920, -150, 1920, 1050);
        var pet = new Rect(-1910, 390, 150, 168);
        var placement = PetChatBubblePlacement.Calculate(pet, work, Bubble, 1.5, 1.5);
        Assert.IsTrue(placement.AbovePet);
        Assert.AreEqual(new Int32Rect(-1920, 126, 480, 258), placement.Bounds);
        Assert.AreEqual(85 / 1.5, placement.TipX, .001);
    }

    [TestMethod]
    public void AtTopRightTheBubbleFlipsBelowAndKeepsItsTailOnTheCharacter()
    {
        var placement = PetChatBubblePlacement.Calculate(new Rect(900, 8, 100, 112),
            new Rect(0, 0, 1000, 700), Bubble, 1, 1);
        Assert.IsFalse(placement.AbovePet);
        Assert.AreEqual(new Int32Rect(680, 124, 320, 172), placement.Bounds);
        Assert.AreEqual(270d, placement.TipX);
    }

    [TestMethod]
    public void SmallWorkAreaClipsBothDimensionsAndAvoidsTheTaskbar()
    {
        var placement = PetChatBubblePlacement.Calculate(new Rect(105, 105, 130, 70),
            new Rect(80, 65, 200, 130), Bubble, 1, 1);
        Assert.AreEqual(new Int32Rect(80, 65, 200, 130), placement.Bounds);
        Assert.AreEqual(90d, placement.TipX);
    }

    [TestMethod]
    public void GrowingUpwardsKeepsTheTailByThePetButFlipsAwayFromTheToolbar()
    {
        var pet = new Rect(340, 260, 80, 90);
        var work = new Rect(0, 0, 800, 600);
        var shortSize = new Size(288, 116);
        var tallSize = new Size(288, 220);
        var farToolbar = new Rect(580, 15, 210, 60);
        var shortBubble = PetChatBubblePlacement.Calculate(pet, work, shortSize, 1, 1, farToolbar);
        var tallBubble = PetChatBubblePlacement.Calculate(pet, work, tallSize, 1, 1, farToolbar);
        Assert.IsTrue(shortBubble.AbovePet && tallBubble.AbovePet);
        Assert.IsGreaterThan(tallBubble.Bounds.Y, shortBubble.Bounds.Y);
        Assert.AreEqual(shortBubble.Bounds.Y + shortBubble.Bounds.Height, tallBubble.Bounds.Y + tallBubble.Bounds.Height);
        Assert.AreEqual(shortBubble.TipX, tallBubble.TipX);

        var toolbar = new Rect(300, 110, 200, 80);
        var flipped = PetChatBubblePlacement.Calculate(pet, work, shortSize, 1, 1, toolbar);
        Assert.IsFalse(flipped.AbovePet);
        var bounds = new Rect(flipped.Bounds.X, flipped.Bounds.Y, flipped.Bounds.Width, flipped.Bounds.Height);
        Assert.IsFalse(toolbar.IntersectsWith(bounds));
        Assert.AreEqual(pet.Left + pet.Width / 2, bounds.Left + flipped.TipX, .01);
    }
}
