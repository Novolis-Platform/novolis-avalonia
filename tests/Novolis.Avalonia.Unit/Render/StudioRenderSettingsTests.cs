using Novolis.Avalonia.Render;

namespace Novolis.Avalonia.Unit.Render;

public sealed class StudioRenderSettingsTests
{
    [Test]
    public async Task HeroPreset_SetsFourKQuality()
    {
        var settings = new StudioRenderSettings();
        settings.ApplyPreset("hero");
        await Assert.That(settings.Width).IsEqualTo(3840);
        await Assert.That(settings.Height).IsEqualTo(2160);
        await Assert.That(settings.Samples).IsEqualTo(128);
        await Assert.That(settings.PathTraceSamples).IsEqualTo(64);
        await Assert.That(settings.RaylibScale).IsEqualTo(1);
        var size = settings.CurrentViewSize(1100.0 / 720.0);
        await Assert.That(size.Height).IsEqualTo(2160);
        await Assert.That(size.Width).IsEqualTo(3300);
    }

    [Test]
    public async Task SaveAndLoad_RoundTripsCinemaFeatures()
    {
        var path = Path.Combine(Path.GetTempPath(), "studio-render-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new StudioRenderSettings { Engine = "cycles" };
            settings.ApplyPreset("preview");
            settings.Engine = "cycles";
            settings.Format = "jpeg";
            settings.Antialias = "geometry";
            settings.LockRatio = false;
            settings.Alpha = true;
            settings.TransparentBackground = true;
            settings.AmbientOcclusion = false;
            settings.AmbientStrength = 1.5;
            settings.AutoSave = true;
            settings.Camera = "Front";
            settings.FrameMode = "all";
            settings.FrameStart = 2;
            settings.FrameEnd = 8;
            settings.Save(path);

            var loaded = StudioRenderSettings.Load(path);
            await Assert.That(loaded.Engine).IsEqualTo("cycles");
            await Assert.That(loaded.Format).IsEqualTo("jpeg");
            await Assert.That(loaded.Antialias).IsEqualTo("geometry");
            await Assert.That(loaded.LockRatio).IsFalse();
            await Assert.That(loaded.Alpha).IsTrue();
            await Assert.That(loaded.TransparentBackground).IsTrue();
            await Assert.That(loaded.AmbientOcclusion).IsFalse();
            await Assert.That(loaded.AmbientStrength).IsEqualTo(1.5);
            await Assert.That(loaded.AutoSave).IsTrue();
            await Assert.That(loaded.Camera).IsEqualTo("Front");
            await Assert.That(loaded.FrameMode).IsEqualTo("all");
            await Assert.That(loaded.FrameStart).IsEqualTo(2);
            await Assert.That(loaded.FrameEnd).IsEqualTo(8);
            await Assert.That(loaded.EffectivePathTraceSamples).IsEqualTo(4);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Test]
    public async Task CopyAs_WritesJpeg()
    {
        var folder = Path.Combine(Path.GetTempPath(), "studio-render-image-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var png = Path.Combine(folder, "still.png");
        var jpg = Path.Combine(folder, "still.jpg");
        try
        {
            using (var bitmap = new SkiaSharp.SKBitmap(8, 8))
            {
                bitmap.Erase(SkiaSharp.SKColors.CadetBlue);
                using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
                using var stream = File.Create(png);
                data.SaveTo(stream);
            }

            StudioRenderImage.CopyAs(png, jpg, "jpeg");
            await Assert.That(File.Exists(jpg)).IsTrue();
            await Assert.That(new FileInfo(jpg).Length).IsGreaterThan(32);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }
}
