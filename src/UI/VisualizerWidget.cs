using NotchPeninsula.Plugins;
using SkiaSharp;

namespace NPS.AudioVisualizer;

/// <summary>
/// 灵动岛上的迷你频谱组件：柱形 / 双声道 两种样式，使用宿主 AutoWidth 协议布局。
/// 左键单击与右键默认行为一致：开合详情页。
/// </summary>
internal sealed class VisualizerWidget : IAutoWidthWidget
{
    private const float PadX = 4f;
    private const float SpectrumTransitionMs = 180f;

    private readonly AudioVisualizerPlugin _plugin;
    private readonly VisualizerDetailPage _detail;
    private IPluginHost? _host;
    private long? _lastSpectrumTick;
    private float _spectrumProgress;
    private bool _hadSpectrumInput;

    public VisualizerWidget(AudioVisualizerPlugin plugin)
    {
        _plugin = plugin;
        _detail = new VisualizerDetailPage(plugin); // 详情页建一次缓存，别每次访问都 new
    }

    public string Id => "com.nps.audiovisualizer.widget";
    public string DisplayName => "音频频谱";
    public IDetailPage? DetailPage => _detail;

    public Box? Layout(float availableHeight)
    {
        if (_plugin.WidgetHidden) return null;

        var (bar, gap) = BarMetrics.For(_plugin.State.Thickness, detail: false);
        float span = VisualizerState.Bands * bar + (VisualizerState.Bands - 1) * gap;
        float inset = PadX - WidgetKit.AutoPadX;
        return WidgetKit.Row(WidgetKit.Gap(inset), WidgetKit.Icon(span), WidgetKit.Gap(inset));
    }

    public void Draw(SKCanvas canvas, SKRect rect, WidgetFrame frame)
    {
        if (frame.Alpha == 0) return;

        var st = _plugin.State;
        st.Feed(frame.Bars, _plugin.Stereo.FrontL, _plugin.Stereo.FrontR); // 只当帧读取
        bool dual = st.Style == VisualizerState.StyleDual;
        float bars = UpdateSpectrumVisibility(st.HasSpectrumInput(dual));
        byte barAlpha = (byte)(frame.Alpha * bars);

        var content = WidgetKit.ContentRect(rect);
        float inset = PadX - WidgetKit.AutoPadX;
        float spectrumLeft = content.Left + inset;
        float spectrumWidth = content.Width - inset * 2f;
        float maxH = Math.Max(6f, content.Height - 6f);
        var (barW, gap) = BarMetrics.For(st.Thickness, detail: false);
        bool glow = SpectrumPaint.UseGlow(st);

        // 双声道：上左下右，无声音时居中一条线
        if (dual)
        {
            DrawDual(canvas, rect, frame, st, maxH, barW, gap, glow, bars, barAlpha);
            return;
        }

        // 柱形
        float lineY = content.Bottom - 1f;
        if (bars < 1f)
        {
            using var line = new SKPaint
            {
                IsAntialias = true,
                Color = frame.Theme.SubTextColor.WithAlpha((byte)(frame.Alpha * 0.55f * (1f - bars))),
            };
            canvas.DrawRect(spectrumLeft, lineY, spectrumWidth, 1f, line);
        }
        if (barAlpha == 0) return;

        float bottom = lineY - 2f * bars;
        float radius = Math.Min(1.8f, barW * 0.4f);
        for (int i = 0; i < VisualizerState.Bands; i++)
        {
            float h = st.Smooth[i] * maxH * bars;
            float x = spectrumLeft + i * (barW + gap);
            SpectrumPaint.DrawGlowBar(canvas, new SKRect(x, bottom - h, x + barW, bottom),
                radius, SpectrumPaint.ColorFor(st, i, frame), barAlpha, glow);
        }
    }

    private float UpdateSpectrumVisibility(bool hasSpectrumInput)
    {
        long now = Environment.TickCount64;
        if (_lastSpectrumTick is long lastTick)
        {
            // 两帧之间沿用上一帧的方向，输入恢复时从当前进度反向过渡。
            float step = (now - lastTick) / SpectrumTransitionMs;
            _spectrumProgress = Math.Clamp(_spectrumProgress + (_hadSpectrumInput ? step : -step), 0f, 1f);
        }
        else
        {
            _spectrumProgress = hasSpectrumInput ? 1f : 0f;
        }
        _lastSpectrumTick = now;
        _hadSpectrumInput = hasSpectrumInput;
        return _spectrumProgress * _spectrumProgress * (3f - 2f * _spectrumProgress);
    }

    /// <summary>双声道：上半左耳、下半右耳；无声音时居中一条线（主题文字色，深色主题下即白线）。</summary>
    private static void DrawDual(SKCanvas canvas, SKRect rect, WidgetFrame frame, VisualizerState st,
        float maxH, float barW, float gap, bool glow, float bars, byte barAlpha)
    {
        float cy = rect.MidY;
        float half = Math.Max(3f, maxH * 0.5f - 1.5f);

        float idle = 1f - bars;
        float lineHeight = 1f + 0.6f * idle;
        float lineOpacity = 0.25f + 0.65f * idle;
        using (var line = new SKPaint { IsAntialias = true, Color = frame.Theme.TextColor.WithAlpha((byte)(frame.Alpha * lineOpacity)) })
            canvas.DrawRect(rect.Left + 3f, cy - lineHeight * 0.5f, rect.Width - 6f, lineHeight, line);
        if (barAlpha == 0) return;

        float offset = 2f * bars;
        float radius = Math.Min(1.6f, barW * 0.4f);
        for (int i = 0; i < VisualizerState.Bands; i++)
        {
            float x = rect.Left + PadX + i * (barW + gap);
            float leftHeight = Math.Max(1f, st.SmoothL[i] * half) * bars;
            float rightHeight = Math.Max(1f, st.SmoothR[i] * half) * bars;
            var color = SpectrumPaint.ColorFor(st, i, frame);

            SpectrumPaint.DrawGlowBar(canvas,
                new SKRect(x, cy - offset - leftHeight, x + barW, cy - offset),
                radius, color, barAlpha, glow);
            SpectrumPaint.DrawGlowBar(canvas,
                new SKRect(x, cy + offset, x + barW, cy + offset + rightHeight),
                radius, color, barAlpha, glow);
        }
    }

    public WidgetHit HitTest(float x, float y, SKRect rect)
        => x >= 0 && x <= rect.Width && y >= 0 && y <= rect.Height
            ? new WidgetHit("toggle")
            : WidgetHit.None;

    public void OnLeftClick(string? action, float x, float y)
        => _host?.ToggleDetailPage(Id); // 左键与右键行为一致：开合详情页

    public void OnRightClick() { } // 右键维持宿主默认行为（展开详情页）

    public void OnActivate(IPluginHost host)
    {
        _host = host;
        _plugin.ReadSettings(host); // 读回上次保存的样式 / 粗细 / 配色 / 灵敏度
        _detail.Attach(host);
    }

    public void OnDeactivate() { }
}
