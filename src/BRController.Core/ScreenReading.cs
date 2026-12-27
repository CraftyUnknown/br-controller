using System.Diagnostics;

namespace BRController.Core;

/// <summary>Pixels as Windows delivers them: blue, green, red, unused; top row first.</summary>
public sealed record ScreenImage(int Width, int Height, byte[] Bgra)
{
    public (int R, int G, int B) this[int x, int y]
    {
        get { var i = (y * Width + x) * 4; return (Bgra[i + 2], Bgra[i + 1], Bgra[i]); }
    }
}

public readonly record struct PixelBox(int X, int Y, int Width, int Height);

/// <summary>Access to what the game window currently shows.</summary>
public interface IGameScreen
{
    /// <summary>Size of the picture area of the game window, or null when there is no such window.</summary>
    (int Width, int Height)? Size();
    ScreenImage? Grab(PixelBox box);
}

/// <summary>
/// Where one handle gauge is, in pixels from the bottom centre of the window (where the game anchors its
/// driving display), and at which share of the gauge's height its marks are.
/// </summary>
public sealed class Gauge
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    /// <summary>Full power, or full service on a separate brake gauge.</summary>
    public double Full { get; set; }
    public double Off { get; set; }
    /// <summary>Combined gauge only.</summary>
    public double FullBrake { get; set; }
    /// <summary>Still the standard position, which may be drawn larger on bigger windows.</summary>
    public bool IsStandard { get; set; } = true;

    public PixelBox In(int windowWidth, int windowHeight, double scale = 1)
    {
        var x = Math.Clamp((int)Math.Round(windowWidth / 2.0 + Left * scale), 0, windowWidth - 1);
        var y = Math.Clamp((int)Math.Round(windowHeight + Top * scale), 0, windowHeight - 1);
        return new(x, y,
            Math.Clamp((int)Math.Round(Width * scale), 1, windowWidth - x),
            Math.Clamp((int)Math.Round(Height * scale), 1, windowHeight - y));
    }

    public void MoveTo(PixelBox box, int windowWidth, int windowHeight)
    {
        (Left, Top, Width, Height) = (box.X - windowWidth / 2.0, box.Y - windowHeight, box.Width, box.Height);
        IsStandard = false;
    }
}

/// <summary>Settings for reading the handle. Standard positions were measured by BRautodrive at 1920 x 1080.</summary>
public sealed class ScreenConfig
{
    public bool Enabled { get; set; }
    public Gauge Combined { get; set; } = StandardCombined();
    public Gauge Brake { get; set; } = StandardBrake();
    public Gauge Power { get; set; } = StandardPower();

    public static Gauge StandardCombined() => new() { Left = 74, Top = -126, Width = 78, Height = 115, Full = 0.09, Off = 0.49, FullBrake = 0.804 };
    public static Gauge StandardBrake() => new() { Left = 28, Top = -126, Width = 73, Height = 115, Full = 0.27, Off = 0.89 };
    public static Gauge StandardPower() => new() { Left = 119, Top = -126, Width = 66, Height = 115, Full = 0.12, Off = 0.89 };
}

/// <summary>Handle position shown by the game. Power and brake are 0..1.</summary>
public sealed record ScreenReading(double Power, double Brake, bool Emergency, long Timestamp)
{
    public double AgeMs => Stopwatch.GetElapsedTime(Timestamp).TotalMilliseconds;
}

public static class GaugeReader
{
    /// <summary>Position on a one-handle gauge: power above the off mark, brake below it, emergency at the bottom.</summary>
    public static (double Power, double Brake, bool Emergency) Combined(double bar, Gauge gauge)
    {
        var brakeLength = gauge.FullBrake - gauge.Off;
        if (bar < gauge.Off) return (Share(gauge.Off - bar, gauge.Off - gauge.Full), 0, false);
        // The emergency mark sits a quarter of the brake's length below full service.
        return (0, Share(bar - gauge.Off, brakeLength), bar > gauge.FullBrake + brakeLength * 0.13);
    }

    /// <summary>Position on a separate power or brake gauge: off at the bottom, emergency above full service.</summary>
    public static (double Position, bool Emergency) Single(double bar, Gauge gauge) =>
        (Share(gauge.Off - bar, gauge.Off - gauge.Full), bar < gauge.Full * 0.65);

    private static double Share(double part, double whole) =>
        whole <= 0.01 ? 0 : Math.Clamp(part / whole, 0, 1) is var s && s < 0.03 ? 0 : s;

    /// <summary>Height of the red handle bar as a share of the image, or null when it is not showing.</summary>
    public static double? FindRedBar(ScreenImage image)
    {
        // The bar is the widest unbroken red line. Red lettering on the scale is much narrower.
        var runs = new int[image.Height];
        for (var y = 0; y < image.Height; y++)
        {
            var run = 0;
            for (var x = 0; x < image.Width; x++)
            {
                var (r, g, b) = image[x, y];
                run = r >= 135 && g <= 85 && b <= 85 && r - Math.Max(g, b) >= 65 ? run + 1 : 0;
                runs[y] = Math.Max(runs[y], run);
            }
        }
        var widest = runs.Max();
        if (widest < Math.Max(8, image.Height * 0.08)) return null;
        return Band(runs, Array.IndexOf(runs, widest), widest * 0.6);
    }

    /// <summary>The same for the separate power gauge, whose bar is grey on a dark track.</summary>
    public static double? FindGreyBar(ScreenImage image)
    {
        double Light(int x, int y) { var (r, g, b) = image[x, y]; return (r + g + b) / 3.0; }

        // The track is the columns that are dark nearly everywhere; the bar is where they are not.
        var track = Enumerable.Range(0, image.Width)
            .Where(x => Enumerable.Range(0, image.Height).Count(y => Light(x, y) < 45) > image.Height * 0.6).ToList();
        if (track.Count < 3) return null;
        var rows = Enumerable.Range(0, image.Height).Select(y => track.Average(x => Light(x, y))).ToArray();
        // Skip the rounded ends of the track, where the scenery shows.
        var inner = Enumerable.Range(0, image.Height).Where(y => y > image.Height * 0.05 && y < image.Height * 0.96).ToList();
        var brightest = inner.MaxBy(y => rows[y]);
        var dark = inner.Select(y => rows[y]).Order().ElementAt(inner.Count / 4);
        if (rows[brightest] < dark + 22) return null;
        return Band([.. rows.Select(v => (int)(v - dark))], brightest, (rows[brightest] - dark) * 0.5);
    }

    /// <summary>Middle of the rows around <paramref name="peak"/>; a bar is a thin band, anything taller is not one.</summary>
    private static double? Band(int[] rows, int peak, double threshold)
    {
        int first = peak, last = peak;
        while (first > 0 && rows[first - 1] >= threshold) first--;
        while (last < rows.Length - 1 && rows[last + 1] >= threshold) last++;
        var height = last - first + 1;
        return height < 2 || height > rows.Length * 0.25 ? null : (first + last + 1) / 2.0 / rows.Length;
    }
}

/// <summary>Watches the game window on its own thread, because grabbing the screen can take several milliseconds.</summary>
public sealed class ScreenWatcher : IDisposable
{
    private readonly IGameScreen _screen;
    private readonly Thread _thread;
    private readonly CancellationTokenSource _stop = new();
    private volatile AppConfig _config;

    /// <summary>Reads even while switched off, so the settings page can show whether it would work.</summary>
    public volatile bool Preview;
    public volatile ScreenReading? Latest;
    public volatile string Status = "";
    /// <summary>The gauges as last seen: combined, or brake and power.</summary>
    public volatile IReadOnlyList<ScreenImage> Images = [];
    /// <summary>Where those were in the window, and the height of the handle bar in each as a share.</summary>
    public volatile IReadOnlyList<PixelBox> Boxes = [];
    public volatile IReadOnlyList<double?> Bars = [];

    public ScreenWatcher(AppConfig config, IGameScreen screen)
    {
        (_config, _screen) = (config.Clone(), screen);
        _thread = new Thread(Run) { IsBackground = true, Name = "Screen" };
    }

    public void Launch() => _thread.Start();
    public void Update(AppConfig config) => _config = config.Clone();

    /// <summary>A picture of the whole game window, for marking the gauge.</summary>
    public ScreenImage? TakePicture() => _screen.Size() is { } s ? _screen.Grab(new(0, 0, s.Width, s.Height)) : null;

    private void Run()
    {
        while (!_stop.IsCancellationRequested)
        {
            var c = _config;
            var started = Stopwatch.GetTimestamp();
            if (c.Screen.Enabled || Preview)
            {
                try { Read(c); }
                catch (Exception e) { (Latest, Status) = (null, $"The Roblox window could not be read: {e.Message}"); }
            }
            else (Latest, Status) = (null, "Off");
            // Large windows in the background take long to copy; do not spend more than a fifth of the time on it.
            _stop.Token.WaitHandle.WaitOne((int)Math.Max(70, Stopwatch.GetElapsedTime(started).TotalMilliseconds * 4));
        }
    }

    private void Read(AppConfig c)
    {
        if (_screen.Size() is not { } size)
        {
            (Latest, Images, Bars, Status) = (null, [], [], "Roblox window not found. Start the game first.");
            return;
        }
        var gauges = c.GameHandle == GameHandle.Combined ? new[] { c.Screen.Combined } : [c.Screen.Brake, c.Screen.Power];
        // Standard positions are tried at their measured size and at the size of this window.
        double[] scales = gauges.All(g => g.IsStandard) && size.Height != 1080 ? [1, size.Height / 1080.0] : [1];
        var firstTry = true;
        foreach (var scale in scales)
        {
            var time = Stopwatch.GetTimestamp();
            var boxes = gauges.Select(g => g.In(size.Width, size.Height, scale)).ToList();
            var images = boxes.Select(_screen.Grab).OfType<ScreenImage>().ToList();
            if (images.Count < gauges.Length)
            {
                (Latest, Status) = (null, "The Roblox window is minimised or cannot be captured.");
                return;
            }
            // The first gauge is the combined or the brake one, both with a red bar.
            var bars = images.Select((image, i) => i == 0 ? GaugeReader.FindRedBar(image) : GaugeReader.FindGreyBar(image)).ToList();
            var found = bars.All(b => b is not null);
            if (firstTry || found) (Boxes, Bars, Images) = (boxes, bars, images);
            firstTry = false;
            if (!found) continue;
            (Latest, Status) = (Interpret(gauges, bars, time), "Reading the handle");
            return;
        }
        (Latest, Status) = (null, "No handle bar found. Check that the driving display is showing, or mark the gauge below.");
    }

    private static ScreenReading Interpret(Gauge[] gauges, List<double?> bars, long time)
    {
        if (gauges.Length == 1)
        {
            var (power, brake, emergency) = GaugeReader.Combined(bars[0]!.Value, gauges[0]);
            return new(power, brake, emergency, time);
        }
        var b = GaugeReader.Single(bars[0]!.Value, gauges[0]);
        return new(GaugeReader.Single(bars[1]!.Value, gauges[1]).Position, b.Position, b.Emergency, time);
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (_thread.IsAlive) _thread.Join(2000);
        (_screen as IDisposable)?.Dispose();
    }
}

/// <summary>
/// Compares the handle seen on screen with the estimate and fixes the estimate; the handle driver then
/// moves the handle the rest of the way by itself.
/// </summary>
public sealed class HandleCorrector
{
    private const double SettleMs = 400; // the game animates the bar to its new position
    private const int MaxCorrections = 4;

    private ScreenReading? _previous;
    private HandleTarget _target;
    private int _corrections;

    /// <summary>The screen kept disagreeing, so it is ignored until the lever moves again.</summary>
    public bool GaveUp => _corrections >= MaxCorrections;

    public void Reset() => (_previous, _corrections) = (null, 0);

    /// <summary>Returns true when the estimate was changed.</summary>
    public bool Check(double now, ScreenReading? seen, HandleDriver driver, HandleTarget target, TrainProfile train)
    {
        if (target != _target) (_target, _corrections) = (target, 0);
        if (seen is null || GaveUp || driver.IsBusy || seen.AgeMs > now - driver.IdleSince - SettleMs)
        {
            _previous = null;
            return false;
        }

        // Only believe a position that two separate looks agree on.
        if (ReferenceEquals(seen, _previous)) return false;
        var steady = _previous is { } p && Math.Abs(p.Power - seen.Power) < 0.02 && Math.Abs(p.Brake - seen.Brake) < 0.02;
        _previous = seen;
        if (!steady) return false;

        var (power, brake) = Steps(seen, train);
        if (Agrees(power, driver.Power, train.PowerNotched) && Agrees(brake, driver.Brake, train.BrakeNotched))
        {
            _corrections = 0;
            return false;
        }
        _corrections++;
        _previous = null;
        driver.Place(power, brake);
        return true;
    }

    public static (double Power, double Brake) Steps(ScreenReading seen, TrainProfile t)
    {
        double Scale(double share, int steps, bool notched) => notched ? Math.Round(share * steps) : share * steps;
        return (Scale(seen.Power, t.PowerSteps, t.PowerNotched), Scale(seen.Brake, t.BrakeSteps, t.BrakeNotched));
    }

    private static bool Agrees(double seen, double estimate, bool notched) => Math.Abs(seen - estimate) < (notched ? 0.5 : 0.35);
}
