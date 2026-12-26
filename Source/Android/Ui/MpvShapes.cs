#nullable enable

using System;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Graphics.Drawables.Shapes;
using Color = Android.Graphics.Color;

namespace Orts.Android.Ui;

/// <summary>
/// Expressive 8-level shape scale, connected card geometry, Liquid Glass surface drawables,
/// and morphing circle-to-squircle control drawable from Riteshp2001/mpvRx.
/// </summary>
public static class MpvShapes
{
    public const float ExtraSmallDp = 4f;
    public const float SmallDp = 8f;
    public const float MediumDp = 12f;
    public const float LargeDp = 16f;
    public const float LargeIncreasedDp = 20f;
    public const float ExtraLargeDp = 28f;
    public const float ExtraLargeIncreasedDp = 32f;
    public const float ExtraExtraLargeDp = 48f;
    public const float PillDp = 999f;

    public static GradientDrawable Rounded(Context ctx, Color fill, float radiusDp, Color? stroke = null, float strokeDp = 1f)
    {
        var gd = new GradientDrawable();
        gd.SetColor(fill);
        gd.SetCornerRadius(MpvThemeEngine.DpF(ctx, radiusDp));
        if (stroke.HasValue && strokeDp > 0f)
            gd.SetStroke(Math.Max(1, MpvThemeEngine.Dp(ctx, strokeDp)), stroke.Value);
        return gd;
    }

    public static GradientDrawable RoundedCorners(Context ctx, Color fill, float tl, float tr, float br, float bl, Color? stroke = null, float strokeDp = 1f)
    {
        var gd = new GradientDrawable();
        gd.SetColor(fill);
        float d = ctx.Resources?.DisplayMetrics?.Density ?? 2f;
        gd.SetCornerRadii(new[]
        {
            tl * d, tl * d,
            tr * d, tr * d,
            br * d, br * d,
            bl * d, bl * d
        });
        if (stroke.HasValue && strokeDp > 0f)
            gd.SetStroke(Math.Max(1, (int)Math.Ceiling(strokeDp * d)), stroke.Value);
        return gd;
    }

    /// <summary>
    /// M3 Expressive Connected Card Group corners: 20dp outer ends, 8dp inner adjacent corners.
    /// </summary>
    public static Drawable ConnectedCard(Context ctx, int index, int count, Color? fill = null, Color? stroke = null, bool withRipple = false)
    {
        var p = MpvThemeEngine.Current;
        float outer = LargeIncreasedDp;
        float inner = SmallDp;
        float top = (index == 0) ? outer : inner;
        float bot = (index == count - 1) ? outer : inner;
        var baseBg = RoundedCorners(
            ctx,
            fill ?? p.SurfaceContainer,
            top, top, bot, bot,
            stroke ?? MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.25f),
            1f);
        return withRipple ? WithRipple(baseBg, MpvThemeEngine.WithAlpha(p.Primary, 0.16f)) : baseBg;
    }

    /// <summary>
    /// Layered translucent glass surface matching mpvRx Liquid Glass look:
    /// tonal fill + vertical specular inner top highlight + crisp hairline rim.
    /// </summary>
    public static Drawable GlassSurface(Context ctx, float radiusDp, Color? tintOverride = null, float opacityLevel = -1f, bool forceBorder = true)
    {
        var p = MpvThemeEngine.Current;
        float level = opacityLevel >= 0f ? Math.Clamp(opacityLevel, 0.15f, 1f) : (MpvThemeEngine.GlassOpacityPercent / 100f);
        bool glass = MpvThemeEngine.GlassEnabled;

        Color baseTint = tintOverride ?? (glass ? p.PlayerGlassContainer(level) : p.PlayerContainer(level));
        var fill = new GradientDrawable(
            GradientDrawable.Orientation.TopBottom,
            new[]
            {
                MpvThemeEngine.WithAlpha(MpvThemeEngine.Lighten(baseTint, glass ? 0.14f : 0.04f), baseTint.A / 255f).ToArgb(),
                baseTint.ToArgb()
            });
        fill.SetCornerRadius(MpvThemeEngine.DpF(ctx, radiusDp));

        if (!MpvThemeEngine.GlassBorderEnabled && !forceBorder)
            return fill;

        // Hairline specular border (brighter at top-left, softer at bottom-right)
        Color rimColor = glass
            ? MpvThemeEngine.WithAlpha(Color.White, 0.16f + 0.10f * level)
            : p.PlayerBorder(level);
        fill.SetStroke(Math.Max(1, MpvThemeEngine.Dp(ctx, 1f)), rimColor);
        return fill;
    }

    public static Drawable WithRipple(Drawable content, Color rippleColor, Drawable? mask = null)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            return new RippleDrawable(ColorStateList.ValueOf(rippleColor), content, mask);
        return content;
    }

    /// <summary>
    /// Signature mpvRx AdaptiveControlsButton morphing background:
    /// animates corner fraction smoothly between 0.50 (Circle/Capsule) and 0.28 (Squircle)
    /// when toggled active, plus specular hairline rim and active tonal fill.
    /// </summary>
    public sealed class MorphingControlDrawable : Drawable
    {
        private readonly Context _ctx;
        private float _cornerFraction;
        private Color _fillColor;
        private Color _borderColor;
        private readonly float _strokePx;
        private readonly Paint _fillPaint = new(PaintFlags.AntiAlias);
        private readonly Paint _rimPaint = new(PaintFlags.AntiAlias);
        private readonly Paint _sheenPaint = new(PaintFlags.AntiAlias);
        private readonly RectF _rect = new();
        private readonly bool _drawSheen;

        public MorphingControlDrawable(Context ctx, Color fill, Color border, float cornerFraction = 0.5f, float strokeDp = 1f, bool drawSheen = true)
        {
            _ctx = ctx;
            _fillColor = fill;
            _borderColor = border;
            _cornerFraction = Math.Clamp(cornerFraction, 0f, 0.5f);
            _strokePx = MpvThemeEngine.DpF(ctx, strokeDp);
            _drawSheen = drawSheen;
            _fillPaint.SetStyle(Paint.Style.Fill);
            _rimPaint.SetStyle(Paint.Style.Stroke);
            _rimPaint.StrokeWidth = _strokePx;
            _sheenPaint.SetStyle(Paint.Style.Stroke);
            _sheenPaint.StrokeWidth = Math.Max(1f, _strokePx * 0.9f);
        }

        public float CornerFraction
        {
            get => _cornerFraction;
            set
            {
                float c = Math.Clamp(value, 0f, 0.5f);
                if (Math.Abs(_cornerFraction - c) > 0.001f)
                {
                    _cornerFraction = c;
                    InvalidateSelf();
                }
            }
        }

        public void SetColors(Color fill, Color border)
        {
            _fillColor = fill;
            _borderColor = border;
            InvalidateSelf();
        }

        public override void Draw(Canvas canvas)
        {
            var b = Bounds;
            if (b.Width() <= 0 || b.Height() <= 0) return;

            float halfStroke = _strokePx * 0.5f;
            _rect.Set(b.Left + halfStroke, b.Top + halfStroke, b.Right - halfStroke, b.Bottom - halfStroke);
            float minDim = Math.Min(_rect.Width(), _rect.Height());
            float radius = minDim * _cornerFraction;

            _fillPaint.Color = _fillColor;
            canvas.DrawRoundRect(_rect, radius, radius, _fillPaint);

            if (_drawSheen && _fillColor.A > 18)
            {
                var sheen = new LinearGradient(
                    _rect.Left, _rect.Top, _rect.Left, _rect.Bottom,
                    new[] { Color.Argb(52, 255, 255, 255).ToArgb(), Color.Argb(0, 255, 255, 255).ToArgb(), Color.Argb(18, 255, 255, 255).ToArgb() },
                    new[] { 0f, 0.45f, 1f },
                    Shader.TileMode.Clamp!);
                _sheenPaint.SetShader(sheen);
                canvas.DrawRoundRect(_rect, radius, radius, _sheenPaint);
            }

            if (_borderColor.A > 0 && _strokePx > 0f)
            {
                _rimPaint.Color = _borderColor;
                canvas.DrawRoundRect(_rect, radius, radius, _rimPaint);
            }
        }

        public override int Opacity => (int)Format.Translucent;
        public override void SetAlpha(int alpha) { _fillPaint.Alpha = alpha; InvalidateSelf(); }
        public override void SetColorFilter(ColorFilter? colorFilter) { _fillPaint.SetColorFilter(colorFilter); InvalidateSelf(); }
    }
}
