using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RealtimePetTests
{
    [STATestMethod]
    public void SavedCharacterCanReadAndUseItsFallbackPalmWithoutARenderer()
    {
        using var fixture = new DesktopPetTests.Fixture();
        var pet = fixture.Pet;
        pet.AnimateCompanion = false;
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        fixture.Invoke("NormalizeLayout");
        Assert.AreEqual(DesktopPetCatalog.RealtimePartnerId, fixture.Layout.DesktopPet.CharacterId);
        Assert.AreSame(VPetAnimation.GetClip("black-haired", "readTurn"),
            VPetAnimation.GetClip(pet.CharacterId, "readTurn"));
        Assert.AreNotSame(DesktopPetCatalog.Preview("black-haired"), DesktopPetCatalog.Preview(pet.CharacterId));

        pet.SetStudyPose(FocusCountdownState.Running, false);
        Assert.AreEqual("readLoop", pet.CurrentClip);
        pet.SetStudyPose(FocusCountdownState.Paused, false);
        Assert.AreEqual("readPaused", pet.CurrentClip);
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Gentle));
        var bounds = pet.CharacterBounds;
        var oldPalm = new Point(bounds.X + bounds.Width * 157.5 / 256, bounds.Y + bounds.Height * 86.5 / 256);
        Assert.IsTrue(pet.TryHighFive(oldPalm));
        Assert.AreEqual("readPaused", pet.CurrentClip);
    }

    [STATestMethod]
    [DataRow(DesktopPetCatalog.RealtimePartnerId, true, true, 120_000)]
    [DataRow(DesktopPetCatalog.RealtimePartnerId, true, false, 30_000)]
    [DataRow(DesktopPetCatalog.RealtimePartnerId, false, true, 30_000)]
    [DataRow("black-haired", false, true, 30_000)]
    public void OnlyTheRenderedThreeDimensionalPartnerStaysStandingLongerBeforeNapping(
        string character, bool frameReady, bool motionEnabled, int restAfter)
    {
        using var fixture = new DesktopPetTests.Fixture();
        fixture.Enable(character);
        var pet = fixture.Pet;
        pet.AnimateCompanion = motionEnabled;
        if (frameReady) pet.PresentRealtimeFrame(SyntheticFrame("idle"));
        var timer = (DispatcherTimer)typeof(DesktopPetWidget).GetField("_timer",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(pet)!;
        var elapsed = TimeSpan.Zero;
        while (elapsed < TimeSpan.FromMilliseconds(restAfter))
        {
            Assert.AreEqual("idle", pet.CurrentClip);
            Assert.IsTrue(timer.Interval > TimeSpan.Zero && timer.IsEnabled);
            elapsed += timer.Interval;
            pet.AdvanceAnimation();
        }
        Assert.AreEqual(TimeSpan.FromMilliseconds(restAfter), elapsed);
        Assert.AreEqual("sleepStart", pet.CurrentClip);
        pet.WakeUp();
        foreach (var _ in VPetAnimation.GetClip(character, "sleepEnd").Frames) pet.AdvanceAnimation();
        Assert.AreEqual("idle", pet.CurrentClip);
        pet.Rest();
        Assert.AreEqual("sleepStart", pet.CurrentClip, "Manual rest must not wait for the idle timeout.");
    }

    [STATestMethod]
    public void DisplayedAlphaAndProjectedPalmUseTheSameComposedCoordinates()
    {
        using var fixture = new DesktopPetTests.Fixture();
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        var pet = fixture.Pet;
        pet.AnimateCompanion = false;
        pet.SetSceneEnabled(true);
        pet.SetComposition("tiananmen", .85, -21, 17);
        fixture.Invoke("SetDesktopPetPosition", 180.0, 100.0, false);
        fixture.Measure(1.5);
        var bounds = pet.CharacterBounds;
        Point At(double x, double y) => new(bounds.Left + bounds.Width*x, bounds.Top + bounds.Height*y);
        Point hand = At(.85, .25);

        var idle = SyntheticFrame("idle");
        pet.PresentRealtimeFrame(idle);
        Assert.IsTrue(pet.ContainsCharacterPoint(hand));
        Assert.IsFalse(pet.ContainsCharacterPoint(At(.20, .25)));
        fixture.Window.RootGrid.UpdateLayout();
        // Capture in widget-local DIPs; margins and DPI belong to the parent desktop.
        var artwork = VisualTreeHelper.GetDrawing(pet);
        Assert.IsNotNull(artwork);
        var imageLayer = artwork.Children.OfType<ImageDrawing>().Single(layer => ReferenceEquals(layer.ImageSource, idle.Image));
        Assert.AreEqual(bounds, imageLayer.Rect);
        var local = new DrawingVisual();
        using (var context = local.RenderOpen()) context.DrawDrawing(artwork);
        var rendered = new RenderTargetBitmap((int)Math.Ceiling(pet.ActualWidth*1.5),
            (int)Math.Ceiling(pet.ActualHeight*1.5), 144, 144, PixelFormats.Pbgra32);
        rendered.Render(local);
        var displayedPixel = new byte[4];
        rendered.CopyPixels(new Int32Rect((int)(hand.X*1.5), (int)(hand.Y*1.5), 1, 1),
            displayedPixel, 4, 0);
        CollectionAssert.AreEqual(new byte[] { 0, 0, 255, 255 }, displayedPixel);
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Gentle));
        Assert.IsFalse(pet.TryHighFive(hand), "The new palm has not been drawn yet.");
        pet.PresentRealtimeFrame(SyntheticFrame("highFiveHold"));
        Assert.IsTrue(pet.HighFivePalmBounds.Contains(hand));
        Assert.IsFalse(pet.TryHighFive(At(.20, .25)));
        Assert.IsTrue(pet.TryHighFive(hand));
        Assert.IsFalse(pet.TryHighFive(hand), "A presented frame can complete the invitation only once.");

        pet.SetCharacter("pixelpaws");
        fixture.Measure(1);
        var hitMap = SampleHits(pet);
        pet.PresentRealtimeFrame(SyntheticFrame("highFiveHold"));
        CollectionAssert.AreEqual(hitMap, SampleHits(pet), "A late frame must not replace the newly selected pet.");
    }

    private static bool[] SampleHits(DesktopPetWidget pet)
    {
        var area = pet.CharacterBounds;
        return (from row in Enumerable.Range(0, 16)
                from col in Enumerable.Range(0, 16)
                select pet.ContainsCharacterPoint(new Point(area.Left + (col+.5)*area.Width/16,
                    area.Top + (row+.5)*area.Height/16))).ToArray();
    }

    [STATestMethod]
    public void SpeechFollowsTheRenderedCrownWhenSittingButNotSmallSwaysOrTheRaisedPalm()
    {
        using var fixture = new DesktopPetTests.Fixture();
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        fixture.Invoke("SetDesktopPetPosition", 300d, 220d, false);
        var pet = fixture.Pet;
        var upright = SyntheticFrame("idle") with { Crown = new(.47, .07) };
        pet.PresentRealtimeFrame(upright);
        fixture.Invoke("ShowPetSpeech", "嗯？靠一会儿也好。");
        var speech = fixture.Window.PetSpeech;
        Assert.IsTrue(speech.IsVisible);
        var standing = speech.Margin;
        pet.PresentRealtimeFrame(upright with { Clip = "highFiveHold", PalmY = .01, Crown = new(.471, .071) });
        Assert.AreEqual(standing, speech.Margin);

        pet.PresentRealtimeFrame(upright with { Clip = "readPaused", Crown = new(.50, .26) });
        Assert.AreEqual(standing.Top + .19 * pet.CharacterBounds.Height, speech.Margin.Top, .01);
        Assert.AreEqual(standing.Left + .03 * pet.CharacterBounds.Width, speech.Margin.Left, .01);
        Assert.AreEqual("嗯？靠一会儿也好。", speech.Message);

        pet.SetCharacter("black-haired");
        Assert.AreEqual(pet.CharacterBounds, pet.SpeechAnchorBounds);
    }

    private static RealtimePetFrame SyntheticFrame(string clip)
    {
        const int size = 16;
        var pixels = new byte[size*size*4];
        for (int y = 2; y <= 6; y++)
        for (int x = 12; x <= 15; x++)
        {
            int offset = (y*size+x)*4;
            pixels[offset + 2] = pixels[offset + 3] = 255;
        }
        var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size*4);
        image.Freeze();
        return new(image, pixels, .85, .25, clip);
    }

    [STATestMethod]
    [TestCategory("NativePetRenderer")]
    public void LayeredWindowReceivesTransparentFramesAndRenderedHandFromWebView2()
    {
        if (!Environment.UserInteractive) Assert.Inconclusive("Requires a Windows desktop session.");
        try { _ = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException) { Assert.Inconclusive("WebView2 Runtime is not installed."); }

        string? originalProfile = Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
        var profile = Directory.CreateTempSubdirectory("DesktopOrganizer-pet-renderer-");
        var originalContext = SynchronizationContext.Current;
        try
        {
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", profile.FullName);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var parameters = new HwndSourceParameters("DesktopOrganizer 3D pet test", 256, 256)
            {
                PositionX = -16000, PositionY = -16000, UsesPerPixelOpacity = true,
                WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080
            };
            using var source = new HwndSource(parameters);
            RealtimePetFrame? last = null;
            bool failed = false;
            int received = 0;
            using var renderer = new DesktopPetRealtimeRenderer(source.Handle, frame => { last = frame; received++; },
                () => failed = true);
            RealtimePetFrame GetFrame(string clip, bool reducedMotion = true, int frames = 1)
            {
                int target = received + frames;
                renderer.SetPose(clip, reducedMotion, 0, 0, 5000);
                var clock = Stopwatch.StartNew();
                var loop = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
                timer.Tick += (_, _) =>
                {
                    if (failed || (last?.Clip == clip && received >= target) || clock.Elapsed >= TimeSpan.FromSeconds(30))
                        loop.Continue = false;
                };
                timer.Start();
                try { Dispatcher.PushFrame(loop); }
                finally { timer.Stop(); }
                Assert.IsFalse(failed, "The native WebView2 renderer reported a failure for " + clip);
                Assert.IsNotNull(last, "The native renderer did not return an image for " + clip);
                Assert.AreEqual(clip, last.Clip);
                Assert.IsTrue(received >= target, "The renderer stopped delivering " + clip + " frames.");
                return last;
            }

            var idle = GetFrame("idle", frames: 6);
            Assert.IsTrue(idle.Image.IsFrozen);
            Assert.AreEqual(idle.Image.PixelWidth*idle.Image.PixelHeight*4, idle.Pixels.Length);
            Assert.AreEqual(0, idle.Pixels[3], "The transparent canvas must not block the desktop corner.");
            int opaque = 0;
            for (int i = 3; i < idle.Pixels.Length; i += 4) if (idle.Pixels[i] > 32) opaque++;
            Assert.IsTrue(opaque > idle.Pixels.Length/120 && opaque < idle.Pixels.Length/6);
            AssertCrownTouchesHat(idle);
            var planted = idle.Ground ?? throw new AssertFailedException("Standing shoes require ground anchors.");
            Assert.IsTrue(Math.Abs(planted.Left.Ground.Y - planted.Right.Ground.Y) > .0035,
                "Reduced motion should retain the stagger of the relaxed stance.");
            var later = GetFrame("idle", reducedMotion: false, frames: 10).Ground;
            Assert.IsNotNull(later);
            foreach (var (before, after) in new[] { (planted.Left, later.Left), (planted.Right, later.Right) })
            {
                Assert.IsTrue(before.Height < .025 && after.Height < .025, "Both soles should meet the floor.");
                Assert.IsTrue((after.Ground - before.Ground).Length < .004, "Breathing must not slide a planted foot.");
            }
            var held = GetFrame("highFiveHold");
            AssertCrownTouchesHat(held);
            Assert.IsTrue(held.PalmY < idle.PalmY - .12, "The projected palm must move from the hip to the raised hand.");
            int x = (int)(held.PalmX*held.Image.PixelWidth), y = (int)(held.PalmY*held.Image.PixelHeight);
            Assert.IsTrue(x >= 0 && x < held.Image.PixelWidth && y >= 0 && y < held.Image.PixelHeight);
            Assert.IsTrue(held.Pixels[(y*held.Image.PixelWidth+x)*4+3] > 32,
                "The palm reported by the runtime must lie on visible character pixels.");
            AssertLongStandingMotion(renderer);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", originalProfile);
            // Runtime child processes may still be releasing files after the controller closes.
            for (int i = 0; i < 30 && Directory.Exists(profile.FullName); i++)
            {
                try { Directory.Delete(profile.FullName, true); }
                catch (IOException) { Thread.Sleep(100); }
                catch (UnauthorizedAccessException) { Thread.Sleep(100); }
            }
        }
    }

    private static void AssertLongStandingMotion(DesktopPetRealtimeRenderer renderer)
    {
        var browser = (CoreWebView2)typeof(DesktopPetRealtimeRenderer).GetField("_browser",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(renderer)!;
        // Exercise the packaged rig with an animation clock rather than waiting several real minutes.
        const string probe = """
            (async () => {
                const rig = await StudyPet3D.createCharacter(THREE);
                const state = {time:0, idle:true, reducedMotion:false, sit:0, reading:0, pause:0,
                    highFive:0, contact:0, lookX:0, lookY:0, reachX:0, reachY:0, page:0};
                const joint = name => rig.root.getObjectByName("J_Bip_" + name);
                const [hips, left, right, leftShoe, rightShoe] =
                    ["C_Hips","L_Hand","R_Hand","L_Foot","R_Foot"].map(joint);
                const at = node => node.getWorldPosition(new THREE.Vector3());
                rig.pose(state);
                const feet = [at(leftShoe), at(rightShoe)];
                const center = (feet[0].x + feet[1].x) / 2;
                const lowWrist = at(right).y - at(hips).y;
                let changed = false, returned = false, handsLowered = false, handsSwapped = false;
                for (let i = 0; i < 400; i++) {
                    state.time += .25;
                    rig.pose(state);
                    if (at(leftShoe).distanceTo(feet[0]) > .005 || at(rightShoe).distanceTo(feet[1]) > .005)
                        return "A planted shoe moved during the standing cycle.";
                    const hip = at(hips), ly = at(left).y - hip.y, ry = at(right).y - hip.y;
                    if (!handsSwapped && Math.max(ly, ry) < lowWrist + .035) handsLowered = true;
                    if (hip.x > center + .025) changed = true;
                    if (changed && handsLowered && ry > ly + .06) handsSwapped = true;
                    if (handsSwapped && hip.x < center - .025 && ly > ry + .06) returned = true;
                }
                if (!returned) return "The hips and hands did not trade sides and return with a staggered handoff.";
                state.reducedMotion = true;
                rig.pose(state);
                const joints = [hips,left,right];
                const still = joints.map(at);
                for (let i = 0; i < 240; i++) {
                    state.time += .25;
                    rig.pose(state);
                    if (joints.some((j,n) => at(j).distanceTo(still[n]) > .002))
                        return "Reduced motion must hold the current stance.";
                }
                return "passed";
            })()
            """;
        var parameters = System.Text.Json.JsonSerializer.Serialize(new { expression = probe, awaitPromise = true, returnByValue = true });
        var sample = browser.CallDevToolsProtocolMethodAsync("Runtime.evaluate", parameters).WaitAsync(TimeSpan.FromSeconds(30));
        var loop = new DispatcherFrame();
        sample.GetAwaiter().OnCompleted(() => loop.Continue = false);
        Dispatcher.PushFrame(loop);
        using var reply = System.Text.Json.JsonDocument.Parse(sample.GetAwaiter().GetResult());
        Assert.IsFalse(reply.RootElement.TryGetProperty("exceptionDetails", out _), reply.RootElement.ToString());
        Assert.AreEqual("passed", reply.RootElement.GetProperty("result").GetProperty("value").GetString());
    }

    private static void AssertCrownTouchesHat(RealtimePetFrame frame)
    {
        var crown = frame.Crown ?? throw new AssertFailedException("The rendered frame must report the cap position.");
        int width = frame.Image.PixelWidth, height = frame.Image.PixelHeight;
        int x = Math.Clamp((int)(crown.X * width), 0, width - 1);
        int top = Enumerable.Range(0, height).First(y => frame.Pixels[(y*width + x)*4 + 3] > 32);
        Assert.AreEqual(top, crown.Y * height, height * .025, "The bubble must point to the top of the rendered cap.");
    }
}
