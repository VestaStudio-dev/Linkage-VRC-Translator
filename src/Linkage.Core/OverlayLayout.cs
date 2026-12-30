namespace VrcTranslator;

public enum OverlayPlace { Bottom, Top, BottomLeft, BottomRight }

public enum OverlaySize { Small, Medium, Large }

public enum OverlayStyle { Bubble, Comic, Subtitle, Bar, Candy }

public enum OverlayLineKind { Other, Own, Sign }

public enum OverlayEdge { Left, Right, TopLeft, TopRight, BottomLeft, BottomRight }

public enum OverlayAlign { Left, Center, Right }

/// <summary>A rectangle on the desktop in physical screen pixels.</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public static PixelRect Empty => default;
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>Place, width and letter size of the subtitle box as fractions of the game window.</summary>
public readonly record struct OverlayPlacement(double Left, double Top, double Width, double Size);

/// <summary>One line shown on the desktop subtitle overlay.</summary>
public sealed record OverlayLine(
    string Key,
    string Main,
    string Sub = "",
    int? Speaker = null,
    OverlayLineKind Kind = OverlayLineKind.Other,
    bool InProgress = false,
    string? Name = null);

/// <summary>A visible overlay line paired with when it disappears.</summary>
public sealed record OverlayEntry(OverlayLine Line, TimeSpan ExpiresAt);

/// <summary>Translated in-game signs shown on the overlay until they expire.</summary>
public sealed record OverlaySigns(IReadOnlyList<Sign> Signs, bool WithOriginal, TimeSpan ExpiresAt);

/// <summary>Current state deciding whether the desktop subtitle overlay may be shown.</summary>
public sealed record OverlayCondition(
    bool Enabled,
    bool OnHeadset,
    bool VrOverlayConnected,
    bool HasContent,
    bool GameFound,
    bool GameMinimized,
    bool GameOrAppInForeground,
    bool IsPreview = false,
    bool IsArranging = false);

/// <summary>Pure calculations for the desktop game subtitle overlay: placement, size, lifetime and visibility.</summary>
public static class OverlayLayout
{
    public const int MaxLines = 4;
    public const int MaxSigns = 5;
    public const int MaxSignLettersWithOriginal = 260;

    public const double MinSize = 0.6;
    public const double MaxSize = 2.0;
    public const double SmallSize = 0.8;
    public const double MediumSize = 1.0;
    public const double LargeSize = 1.25;

    public const double MinWidthFraction = 0.15;
    public const double MaxWidthFraction = 0.96;
    public const int MinWidthPx = 220;
    public const int MinHeightPx = 80;

    public const double DefaultLeft = 0.20;
    public const double DefaultTop = 1.0;
    public const double DefaultWidth = 0.60;

    /// <summary>Multiplier for a quick letter-size option.</summary>
    public static double SizeScale(OverlaySize size) => size switch
    {
        OverlaySize.Small => SmallSize,
        OverlaySize.Large => LargeSize,
        _ => MediumSize,
    };

    /// <summary>Reads a quick size name such as "small", "medium" or "large".</summary>
    public static bool TryParseSize(string text, out double scale)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "small": scale = SmallSize; return true;
            case "medium": scale = MediumSize; return true;
            case "large": scale = LargeSize; return true;
            default: scale = MediumSize; return false;
        }
    }

    /// <summary>Quick size matching <paramref name="size"/>, or null when set to a custom factor.</summary>
    public static OverlaySize? MatchSize(double size)
    {
        if (!double.IsFinite(size)) return null;
        foreach (var preset in new[] { OverlaySize.Small, OverlaySize.Medium, OverlaySize.Large })
            if (Math.Abs(size - SizeScale(preset)) <= 0.02) return preset;
        return null;
    }

    /// <summary>Canonical fractions for one of the four quick places.</summary>
    public static (double Left, double Top, double Width) Preset(OverlayPlace place) => place switch
    {
        OverlayPlace.Top => (0.20, 0.0, 0.60),
        OverlayPlace.BottomLeft => (0.03, 1.0, 0.42),
        OverlayPlace.BottomRight => (0.55, 1.0, 0.42),
        _ => (DefaultLeft, DefaultTop, DefaultWidth),
    };

    /// <summary>Quick place matching the given fractions, or null when arranged by hand.</summary>
    public static OverlayPlace? MatchPlace(double left, double top, double width)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(width)) return null;
        foreach (var place in new[] { OverlayPlace.Bottom, OverlayPlace.Top, OverlayPlace.BottomLeft, OverlayPlace.BottomRight })
        {
            var (pl, pt, pw) = Preset(place);
            if (Math.Abs(left - pl) <= 0.005 && Math.Abs(top - pt) <= 0.005 && Math.Abs(width - pw) <= 0.005)
                return place;
        }
        return null;
    }

    /// <summary>How lines align horizontally inside the subtitle box based on where it sits.</summary>
    public static OverlayAlign AlignOf(double left, double width)
    {
        var center = left + width / 2.0;
        if (left <= 0.12 && center < 0.42) return OverlayAlign.Left;
        if (left + width >= 0.88 && center > 0.58) return OverlayAlign.Right;
        return OverlayAlign.Center;
    }

    public static OverlayPlacement PlacementOf(OverlayConfig config) =>
        new(config.Left, config.Top, config.Width, config.Size);

    /// <summary>Main letter size in physical pixels: about 1/38 of the game's height times the size factor.</summary>
    public static double FontSize(int gameHeight, double size)
    {
        if (gameHeight <= 0) return 12;
        var scale = double.IsFinite(size) ? Math.Clamp(size, MinSize, MaxSize) : MediumSize;
        return Math.Clamp(gameHeight / 38.0 * scale, 12, 120);
    }

    /// <summary>Default height in physical pixels for the subtitle band, leaving room for up to four lines.</summary>
    public static int BandHeight(int gameHeight, double size)
    {
        if (gameHeight <= 0) return 0;
        var padY = PadY(gameHeight);
        var availH = Math.Max(1, gameHeight - 2 * padY);
        var scale = double.IsFinite(size) ? Math.Clamp(size, MinSize, MaxSize) : MediumSize;
        var fraction = Math.Clamp(0.24 + 0.16 * scale, 0.30, 0.58);
        return Math.Clamp((int)Math.Round(gameHeight * fraction), Math.Min(availH, MinHeightPx), availH);
    }

    /// <summary>Where the subtitle box sits inside <paramref name="game"/>, in physical pixels.</summary>
    /// <param name="boxHeight">Optional measured pixel height (used while arranging the frame).</param>
    public static PixelRect Rect(PixelRect game, OverlayPlacement placement, int? boxHeight = null)
    {
        if (game.IsEmpty) return PixelRect.Empty;
        var (padX, padY) = (PadX(game.Width), PadY(game.Height));
        var availW = Math.Max(1, game.Width - 2 * padX);
        var availH = Math.Max(1, game.Height - 2 * padY);
        var (minW, maxW) = WidthBounds(game, availW);

        var widthFrac = double.IsFinite(placement.Width) && placement.Width > 0
            ? Math.Clamp(placement.Width, MinWidthFraction, MaxWidthFraction)
            : DefaultWidth;
        var leftFrac = double.IsFinite(placement.Left)
            ? Math.Clamp(placement.Left, 0.0, Math.Max(0.0, 1.0 - widthFrac))
            : DefaultLeft;
        var topFrac = double.IsFinite(placement.Top) ? Math.Clamp(placement.Top, 0.0, 1.0) : DefaultTop;

        var desiredW = (int)Math.Round(game.Width * widthFrac);
        var width = Math.Clamp(desiredW, minW, maxW);
        // Preserve horizontal anchoring (left, centered, or right) when a tiny or ultrawide window clamps width.
        var slack = 1.0 - widthFrac;
        var anchorX = slack > 0.001 ? Math.Clamp(leftFrac / slack, 0.0, 1.0) : 0.5;
        var rawLeft = game.Left + (int)Math.Round(leftFrac * game.Width + anchorX * (desiredW - width));
        var left = Math.Clamp(rawLeft, game.Left + padX, game.Right - padX - width);

        var minH = Math.Min(availH, MinHeightPx);
        var height = boxHeight is { } custom
            ? Math.Clamp(custom, minH, availH)
            : BandHeight(game.Height, placement.Size);
        var top = game.Top + padY + (int)Math.Round(topFrac * (availH - height));
        return new PixelRect(left, top, width, height);
    }

    public static PixelRect Rect(PixelRect game, OverlayConfig config, int? boxHeight = null) =>
        Rect(game, PlacementOf(config), boxHeight);

    /// <summary>Moves the subtitle box by <paramref name="dx"/>, <paramref name="dy"/> physical pixels, keeping it inside <paramref name="game"/>.</summary>
    public static OverlayPlacement Move(PixelRect game, OverlayPlacement current, int dx, int dy, int? boxHeight = null)
    {
        if (game.IsEmpty) return current;
        var rect = Rect(game, current, boxHeight);
        var (padX, padY) = (PadX(game.Width), PadY(game.Height));
        var availH = Math.Max(1, game.Height - 2 * padY);

        var left = Math.Clamp(rect.Left + dx, game.Left + padX, game.Right - padX - rect.Width);
        var top = Math.Clamp(rect.Top + dy, game.Top + padY, game.Bottom - padY - rect.Height);

        var widthFrac = Math.Clamp(rect.Width / (double)game.Width, MinWidthFraction, MaxWidthFraction);
        var leftFrac = Math.Clamp((left - game.Left) / (double)game.Width, 0.0, Math.Max(0.0, 1.0 - widthFrac));
        var spanY = availH - rect.Height;
        var topFrac = spanY > 0 ? Math.Clamp((top - (game.Top + padY)) / (double)spanY, 0.0, 1.0) : current.Top;
        return current with { Left = Math.Round(leftFrac, 4), Top = Math.Round(topFrac, 4), Width = Math.Round(widthFrac, 4) };
    }

    /// <summary>Resizes the subtitle box by dragging an edge or corner, keeping width and letter size within safe bounds.</summary>
    public static OverlayPlacement Resize(PixelRect game, OverlayPlacement current, OverlayEdge edge, int dx, int dy, int? boxHeight = null)
    {
        if (game.IsEmpty) return current;
        var rect = Rect(game, current, boxHeight);
        var padX = PadX(game.Width);
        var availW = Math.Max(1, game.Width - 2 * padX);
        var (minW, maxW) = WidthBounds(game, availW);
        var (minLeft, maxRight) = (game.Left + padX, game.Right - padX);

        var (left, right) = (rect.Left, rect.Right);
        if (edge is OverlayEdge.Left or OverlayEdge.TopLeft or OverlayEdge.BottomLeft)
        {
            var proposed = Math.Clamp(left + dx, minLeft, right - minW);
            if (right - proposed > maxW) proposed = right - maxW;
            left = proposed;
        }
        else if (edge is OverlayEdge.Right or OverlayEdge.TopRight or OverlayEdge.BottomRight)
        {
            var proposed = Math.Clamp(right + dx, left + minW, maxRight);
            if (proposed - left > maxW) proposed = left + maxW;
            right = proposed;
        }

        var width = Math.Clamp(right - left, minW, maxW);
        var widthFrac = Math.Clamp(width / (double)game.Width, MinWidthFraction, MaxWidthFraction);
        var leftFrac = Math.Clamp((left - game.Left) / (double)game.Width, 0.0, Math.Max(0.0, 1.0 - widthFrac));

        var size = current.Size;
        if (edge is OverlayEdge.TopLeft or OverlayEdge.TopRight or OverlayEdge.BottomLeft or OverlayEdge.BottomRight)
        {
            // Pulling a bottom corner downward or a top corner upward grows the letters.
            var signedDy = edge is OverlayEdge.TopLeft or OverlayEdge.TopRight ? -dy : dy;
            var scalePerPx = 1.0 / Math.Max(180.0, game.Height * 0.25);
            size = ScaleSize(size, signedDy * scalePerPx);
        }

        return current with { Left = Math.Round(leftFrac, 4), Width = Math.Round(widthFrac, 4), Size = size };
    }

    /// <summary>Adjusts the letter-size factor within the allowed range (0.6 to 2.0).</summary>
    public static double ScaleSize(double size, double delta) =>
        Math.Round(Math.Clamp((double.IsFinite(size) ? size : MediumSize) + delta, MinSize, MaxSize), 2);

    /// <summary>How long one subtitle line stays visible: 4 s plus 1 s for every 12 letters, at most 15 s.</summary>
    public static TimeSpan StayDuration(string text)
    {
        var letters = text?.Length ?? 0;
        return TimeSpan.FromSeconds(Math.Clamp(4.0 + letters / 12.0, 4.0, 15.0));
    }

    /// <summary>How long translated signs stay visible, matching the VR overlay.</summary>
    public static TimeSpan SignStayDuration(IEnumerable<Sign> signs)
    {
        var letters = signs.Sum(sign => sign.Translation?.Length ?? 0);
        return TimeSpan.FromSeconds(Math.Clamp(4 + letters / 5, 8, 30));
    }

    /// <summary>Long sign blocks drop the original text so the translations stay readable.</summary>
    public static bool ShowSignOriginals(IEnumerable<Sign> signs) =>
        signs.Sum(sign => sign.Text.Length + (sign.Translation?.Length ?? 0)) <= MaxSignLettersWithOriginal;

    /// <summary>Whether the overlay may be visible at all in the given state.</summary>
    public static bool ShouldShow(OverlayCondition state)
    {
        if (state.OnHeadset) return false;
        if (state.IsArranging) return state.Enabled;
        if (!state.Enabled || !state.HasContent || !state.GameOrAppInForeground) return false;
        if (state.IsPreview) return true;
        return !state.VrOverlayConnected && state.GameFound && !state.GameMinimized;
    }

    /// <summary>Chooses the rectangle to place the overlay over, or null when it must stay hidden.</summary>
    public static PixelRect? TargetRect(OverlayCondition state, PixelRect? gameRect, PixelRect? screenRect)
    {
        if (!ShouldShow(state)) return null;
        if (!state.GameMinimized && gameRect is { IsEmpty: false }) return gameRect;
        return (state.IsPreview || state.IsArranging) && screenRect is { IsEmpty: false } ? screenRect : null;
    }

    private static int PadX(int gameWidth) => Math.Clamp((int)Math.Round(gameWidth * 0.02), 0, Math.Max(0, (gameWidth - 1) / 2));

    private static int PadY(int gameHeight) => Math.Clamp((int)Math.Round(gameHeight * 0.03), 0, Math.Max(0, (gameHeight - 1) / 2));

    private static (int Min, int Max) WidthBounds(PixelRect game, int availW)
    {
        var minW = Math.Min(availW, Math.Max(MinWidthPx, (int)Math.Round(Math.Min(game.Width, game.Height * 1.8) * MinWidthFraction)));
        // On ultrawide monitors (such as 32:9), cap width relative to height so sentences stay easy to scan.
        var maxW = Math.Min(availW, Math.Max(minW, (int)Math.Round(game.Height * 1.5)));
        return (Math.Max(1, minW), Math.Max(1, maxW));
    }
}

/// <summary>Keeps track of which subtitle lines and signs are visible at a given moment.</summary>
public sealed class OverlayBoard
{
    private const string PreviewPrefix = "preview:";
    private static readonly TimeSpan InProgressLimit = TimeSpan.FromSeconds(15);

    private readonly List<OverlayEntry> _lines = [];
    private OverlaySigns? _signs;
    private TimeSpan? _previewUntil;

    public static string OtherKey(long id) => $"other:{id}";
    public static string OwnKey(long id) => $"own:{id}";
    public static string PreviewKey(int index) => $"{PreviewPrefix}{index}";

    public bool IsPreviewAt(TimeSpan now) => _previewUntil is { } until && until > now;

    /// <summary>Adds a new line or updates an existing line with the same key in place, keeping at most four.</summary>
    public void ShowLine(OverlayLine line, TimeSpan now, TimeSpan? stay = null)
    {
        if (string.IsNullOrWhiteSpace(line.Main) && string.IsNullOrWhiteSpace(line.Sub)) return;
        Prune(now);
        var duration = stay ?? (line.InProgress ? InProgressLimit : OverlayLayout.StayDuration(line.Main));
        var entry = new OverlayEntry(line, now + duration);
        var index = _lines.FindIndex(item => item.Line.Key == line.Key);
        if (index >= 0) _lines[index] = entry;
        else
        {
            _lines.Add(entry);
            while (_lines.Count > OverlayLayout.MaxLines) _lines.RemoveAt(0);
        }
    }

    /// <summary>Shows translated signs (up to five), replacing any earlier sign block in place.</summary>
    public void ShowSigns(IReadOnlyList<Sign> signs, TimeSpan now, TimeSpan? stay = null)
    {
        Prune(now);
        var shown = signs.Take(OverlayLayout.MaxSigns).ToList();
        if (shown.Count == 0)
        {
            _signs = null;
            return;
        }
        _signs = new OverlaySigns(shown, OverlayLayout.ShowSignOriginals(shown), now + (stay ?? OverlayLayout.SignStayDuration(shown)));
    }

    public void ClearSigns() => _signs = null;

    /// <summary>Shows sample lines for previewing placement and size, replacing any earlier preview lines.</summary>
    public void ShowPreview(IReadOnlyList<OverlayLine> samples, TimeSpan now, TimeSpan duration)
    {
        Prune(now);
        _lines.RemoveAll(item => item.Line.Key.StartsWith(PreviewPrefix, StringComparison.Ordinal));
        foreach (var sample in samples) ShowLine(sample, now, duration);
        _previewUntil = now + duration;
    }

    /// <summary>Drops player-owned lines right away when showing own translations is turned off.</summary>
    public void RemoveOwn() => _lines.RemoveAll(item => item.Line.Kind == OverlayLineKind.Own);

    public void Clear()
    {
        _lines.Clear();
        _signs = null;
        _previewUntil = null;
    }

    public void Prune(TimeSpan now)
    {
        _lines.RemoveAll(item => item.ExpiresAt <= now);
        if (_signs is { } signs && signs.ExpiresAt <= now) _signs = null;
        if (_previewUntil is { } until && until <= now) _previewUntil = null;
    }

    public IReadOnlyList<OverlayLine> VisibleLines(TimeSpan now)
    {
        Prune(now);
        return _lines.Select(item => item.Line).ToList();
    }

    public OverlaySigns? VisibleSigns(TimeSpan now)
    {
        Prune(now);
        return _signs;
    }

    public bool HasContent(TimeSpan now)
    {
        Prune(now);
        return _lines.Count > 0 || _signs != null;
    }

    /// <summary>Earliest moment when something currently shown will expire, or null when nothing is shown.</summary>
    public TimeSpan? NextExpiry(TimeSpan now)
    {
        Prune(now);
        TimeSpan? next = _signs?.ExpiresAt;
        foreach (var item in _lines)
            if (next == null || item.ExpiresAt < next) next = item.ExpiresAt;
        if (_previewUntil is { } until && (next == null || until < next)) next = until;
        return next;
    }
}
