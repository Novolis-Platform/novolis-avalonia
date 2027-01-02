using System.Diagnostics;

namespace Novolis.Avalonia.Modeling.Services;

/// <summary>Pipes RGBA frames to ffmpeg as H.264 MP4.</summary>
public sealed class SceneVideoEncoder : IDisposable
{
    private readonly string _path;
    private readonly string _temp;
    private readonly Process _encoder;
    private readonly Stream _stream;
    private bool _finished;

    public SceneVideoEncoder(string output, int width, int height, int fps)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(output);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fps);
        _path = Path.GetFullPath(output);
        _temp = _path + "." + Guid.NewGuid().ToString("N") + ".mp4";
        var evenW = width - (width & 1);
        var evenH = height - (height & 1);
        var info = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[]
                 {
                     "-loglevel", "error",
                     "-f", "rawvideo",
                     "-pix_fmt", "rgba",
                     "-s", $"{width}x{height}",
                     "-framerate", fps.ToString(System.Globalization.CultureInfo.InvariantCulture),
                     "-i", "pipe:0",
                     "-vf", $"scale={evenW}:{evenH}",
                     "-c:v", "libx264",
                     "-preset", "medium",
                     "-crf", "12",
                     "-pix_fmt", "yuv420p",
                     "-movflags", "+faststart",
                     _temp,
                 })
        {
            info.ArgumentList.Add(arg);
        }

        _encoder = Process.Start(info) ?? throw new IOException("Unable to start ffmpeg.");
        _stream = _encoder.StandardInput.BaseStream;
    }

    public void Write(byte[] rgba) => _stream.Write(rgba, 0, rgba.Length);

    public void Finish()
    {
        if (_finished)
            return;
        _finished = true;
        _stream.Close();
        _encoder.WaitForExit();
        if (_encoder.ExitCode != 0)
            throw new IOException($"ffmpeg exited with {_encoder.ExitCode}.");
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.Move(_temp, _path, overwrite: true);
    }

    public void Dispose()
    {
        if (!_encoder.HasExited)
        {
            _encoder.Kill();
            _encoder.WaitForExit();
        }

        _stream.Dispose();
        _encoder.Dispose();
        if (File.Exists(_temp))
            File.Delete(_temp);
    }
}
