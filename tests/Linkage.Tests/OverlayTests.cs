namespace VrcTranslator.Tests;

public class OverlayTests
{
    private static readonly PixelRect FullHd = new(0, 0, 1920, 1080);

    private static OverlayPlacement PresetPlacement(OverlayPlace place, double size = OverlayLayout.MediumSize)
    {
        var (left, top, width) = OverlayLayout.Preset(place);
        return new OverlayPlacement(left, top, width, size);
    }

    private static void AssertInside(PixelRect outer, PixelRect inner)
    {
        Assert.False(inner.IsEmpty);
        Assert.True(inner.Left >= outer.Left, $"Left {inner.Left} < {outer.Left}");
        Assert.True(inner.Top >= outer.Top, $"Top {inner.Top} < {outer.Top}");
        Assert.True(inner.Right <= outer.Right, $"Right {inner.Right} > {outer.Right}");
        Assert.True(inner.Bottom <= outer.Bottom, $"Bottom {inner.Bottom} > {outer.Bottom}");
    }

    [Fact]
    public void Rect_places_each_preset_inside_a_standard_game_window()
    {
        // Offset simulates a second monitor on the right.
        var game = new PixelRect(1920, 100, 1920, 1080);
        var bottom = OverlayLayout.Rect(game, PresetPlacement(OverlayPlace.Bottom));
        var top = OverlayLayout.Rect(game, PresetPlacement(OverlayPlace.Top));
        var left = OverlayLayout.Rect(game, PresetPlacement(OverlayPlace.BottomLeft));
        var right = OverlayLayout.Rect(game, PresetPlacement(OverlayPlace.BottomRight));

        foreach (var rect in new[] { bottom, top, left, right }) AssertInside(game, rect);

        // Bottom and Top are centered horizontally and sit at opposite vertical edges.
        Assert.Equal(bottom.Left - game.Left, game.Right - bottom.Right);
        Assert.Equal(top.Left - game.Left, game.Right - top.Right);
        Assert.True(top.Top < bottom.Top);
        Assert.True(bottom.Bottom > game.Top + game.Height * 0.9);
        Assert.True(top.Top < game.Top + game.Height * 0.1);

        // BottomLeft sits on the left half, BottomRight on the right half, symmetrically.
        Assert.True(left.Left < bottom.Left);
        Assert.True(right.Right > bottom.Right);
        Assert.InRange(Math.Abs((left.Left - game.Left) - (game.Right - right.Right)), 0, 2);
        Assert.Equal(bottom.Bottom, left.Bottom);
        Assert.Equal(bottom.Bottom, right.Bottom);
    }

    [Theory]
    [InlineData(400, 300)]
    [InlineData(200, 150)]
    [InlineData(100, 60)]
    [InlineData(1, 1)]
    [InlineData(500, 900)]
    public void Rect_stays_inside_and_readable_on_tiny_or_portrait_game_windows(int width, int height)
    {
        var game = new PixelRect(50, 40, width, height);
        foreach (var place in Enum.GetValues<OverlayPlace>())
        {
            var rect = OverlayLayout.Rect(game, PresetPlacement(place));
            AssertInside(game, rect);
            if (width >= 260) Assert.True(rect.Width >= OverlayLayout.MinWidthPx);
        }

        // Centered preset stays centered even when clamped up to minimum width.
        var centered = OverlayLayout.Rect(game, PresetPlacement(OverlayPlace.Bottom));
        Assert.InRange(Math.Abs((centered.Left - game.Left) - (game.Right - centered.Right)), 0, 1);
    }

    [Theory]
    [InlineData(3440, 1440)]
    [InlineData(5120, 1440)]
    [InlineData(3840, 1080)]
    public void Rect_caps_width_and_keeps_anchoring_on_very_wide_game_windows(int width, int height)
    {
        var game = new PixelRect(0, 0, width, height);
        var bottom = OverlayLayout.Rect(game, PresetPlacement(OverlayPlace.Bottom));
        var left = OverlayLayout.Rect(game, PresetPlacement(OverlayPlace.BottomLeft));
        var right = OverlayLayout.Rect(game, PresetPlacement(OverlayPlace.BottomRight));

        foreach (var rect in new[] { bottom, left, right })
        {
            AssertInside(game, rect);
            Assert.True(rect.Width <= Math.Ceiling(height * 1.5) + 1);
        }

        // Centered stays centered; left stays near left; right stays near right.
        Assert.InRange(Math.Abs(bottom.Left - (width - bottom.Right)), 0, 1);
        Assert.True(left.Left < width * 0.15);
        Assert.True(right.Right > width * 0.85);
    }

    [Fact]
    public void Rect_returns_empty_for_empty_game_window()
    {
        Assert.True(OverlayLayout.Rect(PixelRect.Empty, PresetPlacement(OverlayPlace.Bottom)).IsEmpty);
        Assert.True(OverlayLayout.Rect(new PixelRect(0, 0, -10, 100), PresetPlacement(OverlayPlace.Bottom)).IsEmpty);
    }

    [Fact]
    public void Move_stays_within_bounds_and_clears_preset_match()
    {
        var start = PresetPlacement(OverlayPlace.Bottom);
        Assert.Equal(OverlayPlace.Bottom, OverlayLayout.MatchPlace(start.Left, start.Top, start.Width));

        // Zero move keeps the rectangle in place.
        var still = OverlayLayout.Move(FullHd, start, 0, 0, boxHeight: 200);
        Assert.Equal(OverlayLayout.Rect(FullHd, start, 200), OverlayLayout.Rect(FullHd, still, 200));

        // Small move shifts by hand and no quick place matches any more.
        var nudged = OverlayLayout.Move(FullHd, start, 80, -120, boxHeight: 200);
        Assert.Null(OverlayLayout.MatchPlace(nudged.Left, nudged.Top, nudged.Width));
        var startRect = OverlayLayout.Rect(FullHd, start, 200);
        var nudgedRect = OverlayLayout.Rect(FullHd, nudged, 200);
        Assert.InRange(nudgedRect.Left - startRect.Left, 78, 82);
        Assert.InRange(nudgedRect.Top - startRect.Top, -122, -118);

        // Extreme drag off any side stays completely inside the game.
        foreach (var (dx, dy) in new[] { (-9000, -9000), (9000, -9000), (-9000, 9000), (9000, 9000) })
        {
            var clamped = OverlayLayout.Move(FullHd, start, dx, dy, boxHeight: 200);
            AssertInside(FullHd, OverlayLayout.Rect(FullHd, clamped, 200));
        }
    }

    [Fact]
    public void Resize_enforces_width_bounds_and_scales_letters_from_corners()
    {
        var start = PresetPlacement(OverlayPlace.Bottom);
        var startRect = OverlayLayout.Rect(FullHd, start, 200);

        // Edge drags change width without altering letter size.
        var narrower = OverlayLayout.Resize(FullHd, start, OverlayEdge.Right, -9000, 0, 200);
        var narrowerRect = OverlayLayout.Rect(FullHd, narrower, 200);
        AssertInside(FullHd, narrowerRect);
        Assert.True(narrowerRect.Width >= OverlayLayout.MinWidthPx);
        Assert.Equal(start.Size, narrower.Size);
        Assert.Equal(startRect.Left, narrowerRect.Left);

        var widerLeft = OverlayLayout.Resize(FullHd, start, OverlayEdge.Left, -9000, 0, 200);
        var widerLeftRect = OverlayLayout.Rect(FullHd, widerLeft, 200);
        AssertInside(FullHd, widerLeftRect);
        Assert.True(widerLeftRect.Width > startRect.Width);
        Assert.Equal(start.Size, widerLeft.Size);

        // Pulling a bottom corner downward grows letters; pulling upward shrinks them.
        var biggerBottom = OverlayLayout.Resize(FullHd, start, OverlayEdge.BottomRight, 100, 150, 200);
        Assert.True(biggerBottom.Size > start.Size);
        var smallerBottom = OverlayLayout.Resize(FullHd, start, OverlayEdge.BottomLeft, 0, -5000, 200);
        Assert.Equal(OverlayLayout.MinSize, smallerBottom.Size);

        // Pulling a top corner upward grows letters; pulling downward shrinks them.
        var biggerTop = OverlayLayout.Resize(FullHd, start, OverlayEdge.TopRight, 0, -5000, 200);
        Assert.Equal(OverlayLayout.MaxSize, biggerTop.Size);
        var smallerTop = OverlayLayout.Resize(FullHd, start, OverlayEdge.TopLeft, 0, 150, 200);
        Assert.True(smallerTop.Size < start.Size);

        // Mouse wheel scaling stays within [0.6, 2.0].
        Assert.Equal(OverlayLayout.MaxSize, OverlayLayout.ScaleSize(1.98, 0.2));
        Assert.Equal(OverlayLayout.MinSize, OverlayLayout.ScaleSize(0.62, -0.2));
        Assert.Equal(OverlayLayout.MediumSize, OverlayLayout.ScaleSize(double.NaN, 0));
    }

    [Fact]
    public void FontSize_scales_with_game_height_and_size_factor()
    {
        Assert.InRange(OverlayLayout.FontSize(1080, 1.0), 27.5, 29.5);
        Assert.True(OverlayLayout.FontSize(1080, OverlayLayout.SmallSize) < OverlayLayout.FontSize(1080, OverlayLayout.MediumSize));
        Assert.True(OverlayLayout.FontSize(1080, OverlayLayout.LargeSize) > OverlayLayout.FontSize(1080, OverlayLayout.MediumSize));
        Assert.Equal(12, OverlayLayout.FontSize(0, 1.0));
        Assert.Equal(12, OverlayLayout.FontSize(200, 0.6));
        Assert.Equal(120, OverlayLayout.FontSize(8000, 2.0));
    }

    [Fact]
    public void MatchPlace_MatchSize_and_AlignOf_cover_presets_and_custom_values()
    {
        foreach (var place in Enum.GetValues<OverlayPlace>())
        {
            var (l, t, w) = OverlayLayout.Preset(place);
            Assert.Equal(place, OverlayLayout.MatchPlace(l, t, w));
        }
        Assert.Null(OverlayLayout.MatchPlace(0.31, 0.52, 0.45));

        Assert.Equal(OverlaySize.Small, OverlayLayout.MatchSize(0.8));
        Assert.Equal(OverlaySize.Medium, OverlayLayout.MatchSize(1.0));
        Assert.Equal(OverlaySize.Large, OverlayLayout.MatchSize(1.25));
        Assert.Null(OverlayLayout.MatchSize(1.42));

        Assert.Equal(OverlayAlign.Center, OverlayLayout.AlignOf(0.20, 0.60));
        Assert.Equal(OverlayAlign.Left, OverlayLayout.AlignOf(0.03, 0.42));
        Assert.Equal(OverlayAlign.Right, OverlayLayout.AlignOf(0.55, 0.42));
    }

    [Theory]
    [InlineData("", 4.0)]
    [InlineData("Hello!", 4.5)]
    [InlineData("123456789012", 5.0)]
    [InlineData("123456789012345678901234", 6.0)]
    public void StayDuration_adds_one_second_for_every_twelve_letters_up_to_fifteen(string text, double expectedSeconds)
    {
        Assert.Equal(expectedSeconds, OverlayLayout.StayDuration(text).TotalSeconds, precision: 2);
        Assert.Equal(15.0, OverlayLayout.StayDuration(new string('a', 500)).TotalSeconds, precision: 2);
    }

    [Fact]
    public void Board_adds_updates_in_place_caps_at_four_and_expires()
    {
        var board = new OverlayBoard();
        var t0 = TimeSpan.Zero;

        // Streaming line is added once and updated in place with the same key.
        board.ShowLine(new OverlayLine(OverlayBoard.OtherKey(1), "Hello", "こんにちは", Speaker: 1, InProgress: true), t0);
        board.ShowLine(new OverlayLine(OverlayBoard.OtherKey(1), "Hello there", "こんにちは", Speaker: 1, InProgress: true), TimeSpan.FromSeconds(1));
        board.ShowLine(new OverlayLine(OverlayBoard.OtherKey(1), "Hello there!", "こんにちは", Speaker: 1, InProgress: false), TimeSpan.FromSeconds(2));

        var single = Assert.Single(board.VisibleLines(TimeSpan.FromSeconds(2)));
        Assert.Equal("Hello there!", single.Main);
        Assert.False(single.InProgress);

        // At most four lines stay visible; a fifth drops the oldest.
        for (var i = 2; i <= 5; i++)
            board.ShowLine(new OverlayLine(OverlayBoard.OtherKey(i), $"Line {i}", Speaker: i), TimeSpan.FromSeconds(2 + i * 0.1));

        var visible = board.VisibleLines(TimeSpan.FromSeconds(3));
        Assert.Equal(4, visible.Count);
        Assert.Equal(["Line 2", "Line 3", "Line 4", "Line 5"], visible.Select(line => line.Main));

        // Own lines can be dropped immediately without touching others.
        board.ShowLine(new OverlayLine(OverlayBoard.OwnKey(1), "My line", "我的话", Kind: OverlayLineKind.Own), TimeSpan.FromSeconds(3.5));
        Assert.Equal(4, board.VisibleLines(TimeSpan.FromSeconds(3.5)).Count);
        board.RemoveOwn();
        Assert.DoesNotContain(board.VisibleLines(TimeSpan.FromSeconds(3.5)), line => line.Kind == OverlayLineKind.Own);

        // After all lines expire, HasContent becomes false and NextExpiry is null.
        Assert.NotNull(board.NextExpiry(TimeSpan.FromSeconds(4)));
        Assert.False(board.HasContent(TimeSpan.FromSeconds(30)));
        Assert.Null(board.NextExpiry(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Board_handles_preview_and_signs_expiry()
    {
        var board = new OverlayBoard();
        var t0 = TimeSpan.FromSeconds(10);

        board.ShowPreview(
            [
                new OverlayLine(OverlayBoard.PreviewKey(1), "First", Speaker: 1),
                new OverlayLine(OverlayBoard.PreviewKey(2), "Second", Speaker: 2),
            ],
            t0,
            TimeSpan.FromSeconds(5));
        Assert.True(board.IsPreviewAt(TimeSpan.FromSeconds(14)));
        Assert.Equal(2, board.VisibleLines(TimeSpan.FromSeconds(14)).Count);
        Assert.False(board.IsPreviewAt(TimeSpan.FromSeconds(15)));
        Assert.Empty(board.VisibleLines(TimeSpan.FromSeconds(15)));

        var signs = Enumerable.Range(1, 8).Select(i => new Sign($"orig {i}", $"trans {i}")).ToList();
        board.ShowSigns(signs, t0);
        var shown = board.VisibleSigns(TimeSpan.FromSeconds(12));
        Assert.NotNull(shown);
        Assert.Equal(OverlayLayout.MaxSigns, shown.Signs.Count);
        Assert.True(shown.WithOriginal);
        Assert.Null(board.VisibleSigns(TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public void ShouldShow_and_TargetRect_follow_all_visibility_conditions()
    {
        var ok = new OverlayCondition(
            Enabled: true,
            OnHeadset: false,
            VrOverlayConnected: false,
            HasContent: true,
            GameFound: true,
            GameMinimized: false,
            GameOrAppInForeground: true);
        var screen = new PixelRect(0, 0, 2560, 1440);

        Assert.True(OverlayLayout.ShouldShow(ok));
        Assert.Equal(FullHd, OverlayLayout.TargetRect(ok, FullHd, screen));

        Assert.False(OverlayLayout.ShouldShow(ok with { Enabled = false }));
        Assert.False(OverlayLayout.ShouldShow(ok with { OnHeadset = true }));
        Assert.False(OverlayLayout.ShouldShow(ok with { VrOverlayConnected = true }));
        Assert.False(OverlayLayout.ShouldShow(ok with { HasContent = false }));
        Assert.False(OverlayLayout.ShouldShow(ok with { GameFound = false }));
        Assert.False(OverlayLayout.ShouldShow(ok with { GameMinimized = true }));
        Assert.False(OverlayLayout.ShouldShow(ok with { GameOrAppInForeground = false }));
        Assert.Null(OverlayLayout.TargetRect(ok with { GameMinimized = true }, FullHd, screen));

        // Preview falls back to the main screen when VRChat is not running or minimized.
        var preview = ok with { IsPreview = true, GameFound = false, GameMinimized = false, VrOverlayConnected = true };
        Assert.True(OverlayLayout.ShouldShow(preview));
        Assert.Equal(screen, OverlayLayout.TargetRect(preview, null, screen));
        Assert.Equal(FullHd, OverlayLayout.TargetRect(preview with { GameFound = true }, FullHd, screen));
        Assert.False(OverlayLayout.ShouldShow(preview with { OnHeadset = true }));

        // Arranging works even while the overlay frame itself is focused and VRChat is closed.
        var arranging = new OverlayCondition(
            Enabled: true, OnHeadset: false, VrOverlayConnected: false, HasContent: false,
            GameFound: false, GameMinimized: false, GameOrAppInForeground: false, IsArranging: true);
        Assert.True(OverlayLayout.ShouldShow(arranging));
        Assert.Equal(screen, OverlayLayout.TargetRect(arranging, null, screen));
        Assert.Equal(FullHd, OverlayLayout.TargetRect(arranging with { GameFound = true }, FullHd, screen));
        Assert.False(OverlayLayout.ShouldShow(arranging with { OnHeadset = true }));
        Assert.False(OverlayLayout.ShouldShow(arranging with { Enabled = false }));
    }
}
