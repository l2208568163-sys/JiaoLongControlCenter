#nullable enable annotations

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using uPLibrary.Networking.M2Mqtt;
using uPLibrary.Networking.M2Mqtt.Messages;
using Windows.Foundation;

namespace JiaoLongLogoMod;

/// <summary>
/// 把控制面板内联挂到主页三张监控卡的占位行（CPU / GPU / 风扇），不弹窗、不加齿轮。
/// 宿主 CCUWinUI 经 IL 裁剪，ToggleSwitch / Slider / ComboBox 构造器、TextAlignment、
/// Path.Stroke、StackPanel.Spacing 等 API 运行时不存在；这里只用反编译代码里实证
/// 调用过的那些，并把危险 setter 各自隔离到独立方法，JIT 失败不影响调用方。
/// </summary>
public static class HomeMod
{
    // 状态

    private sealed class HomeState
    {
        public bool TurboOff;
        public bool PowerPlanHigh = true;
        public int UndervoltSteps;
        public int Spl = 85, Sppt = 120;
        /// <summary>限制最高频率（MHz）。0/负 = 不限；UI 默认给一个保守上限，开关默认关。</summary>
        public int FreqLimit = 4200;
        public int CpuNominalMhz = 3600;
        public int CpuCores = 8, CpuThreads = 16;
        public bool GpuOcOn;
        public int GpuCoreOffset, GpuMemOffset;
        public bool GpuLockOn;
        public int GpuLockMhz = 2100;
        public bool GpuLockSupported;
        public int GpuLockMin = 210, GpuLockMax = 3105;
        public int FanMaxRpm;
        public int TempWall = 95;
        // 每项启用开关（关 = 该项恢复默认/不下发）
        public bool Pl1En = true, Pl2En = true, UvEn = true, CoreEn = true, MemEn = true, LockEn = true, FanRpmEn = true, TempWallEn = true;
        /// <summary>限制频率开关（默认关，避免升级后改变原有睿频行为）。</summary>
        public bool FreqLimitEn;
        public string FanCpuRpm = "-", FanGpuRpm = "-", FanCpuDuty = "-", FanGpuDuty = "-";
        /// <summary>开机自启动（桥接回发的真实 HKCU Run 状态）。</summary>
        public bool StartupEn;
    }

    private static readonly HomeState State = new();
    private static readonly object StateLock = new();
    private static readonly List<double> CpuFreqHistory = new();
    private static readonly List<double> GpuFreqHistory = new();
    private const int HistoryLen = 60;

    private static bool _started;
    private static bool _mqttStarted;
    private static MqttClient? _mqtt;
    private static readonly HashSet<string> _seenTopics = new(StringComparer.Ordinal);
    private static Page? _page;
    private static int _refreshQueued;          // TryEnqueue 刷新去重
    private static bool _enqueueLogged;

    // UI 引用
    private static readonly List<Action> Syncs = new();          // UI tick 回填
    private static Path? _cpuChartPath, _gpuChartPath;

    // 入口

    public static void Init(object pageObj)
    {
        try
        {
            if (_started) return;
            _started = true;
            if (pageObj is not Page page) return;
            _page = page;
            LogoMod.Log("home: init");

            var timer = page.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(700);
            timer.IsRepeating = true;
            var ticks = 0;
            timer.Tick += (s, e) =>
            {
                try
                {
                    ticks++;
                    var cpu = FindByName(page, "cpuRegion");
                    var gpu = FindByName(page, "gpuRegion");
                    var fan = FindByName(page, "fanRegion");
                    if (cpu is null || gpu is null || fan is null)
                    {
                        if (ticks % 10 == 1)
                            LogoMod.Log($"home poll #{ticks}: cpu={(cpu is null ? "-" : "+")} gpu={(gpu is null ? "-" : "+")} fan={(fan is null ? "-" : "+")}");
                        return;
                    }
                    timer.Stop();
                    LogoMod.Log($"home: cards found after {ticks} poll(s)");
                    AttachCard(cpu, "cpu");
                    AttachCard(gpu, "gpu");
                    AttachCard(fan, "fan");
                    StartMqtt();
                    StartUiTimer(page);
                }
                catch (Exception tex)
                {
                    LogoMod.Log("home poll: " + tex.Message);
                }
            };
            timer.Start();
        }
        catch (Exception ex)
        {
            LogoMod.Log("home init: " + ex.Message);
        }
    }

    private static FrameworkElement? FindByName(DependencyObject root, string name)
    {
        try
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                if (VisualTreeHelper.GetChild(root, i) is not { } child) continue;
                if (child is FrameworkElement fe && fe.Name == name) return fe;
                var found = FindByName(child, name);
                if (found is not null) return found;
            }
        }
        catch { }
        return null;
    }

    // 卡片挂载

    private static void AttachCard(FrameworkElement card, string kind)
    {
        try { BuildPanel(kind); }
        catch (Exception ex) { LogoMod.Log($"home panel {kind}: " + ex.Message); }
        try { AttachPanelInline(card, kind); }
        catch (Exception ex) { LogoMod.Log($"home inline {kind}: " + ex.Message); }
    }

    /// <summary>挂进卡片 Grid 已有的占位行。RowDefinitions.Add 会让宿主布局死循环
    /// （整窗黑屏且无异常），只能向既有行添加子元素；占位行高度由宿主计算，面板须紧凑。</summary>
    private static void AttachPanelInline(FrameworkElement card, string kind)
    {
        if (card is not Grid grid)
        {
            LogoMod.Log($"home: {kind} card is {card.GetType().Name}, not Grid");
            return;
        }
        StackPanel? panel = kind switch
        {
            "cpu" => _cpuPanel,
            "gpu" => _gpuPanel,
            _ => _fanPanel
        };
        if (panel is null) { LogoMod.Log($"inline: panel {kind} not built"); return; }

        int row = grid.RowDefinitions.Count - 1;
        if (row < 0) { LogoMod.Log($"inline: {kind} grid has no rows"); return; }

        // 三张卡右侧留白不同，按卡给右缩进，让开关右缘落在本卡数值列上。
        // CPU 卡监控少一行，用负 Margin 上拉（投影里没有 TranslateTransform）。
        double top = kind switch { "cpu" => -40, "gpu" => -10, _ => 16 };
        double right = kind switch { "cpu" => 18, "gpu" => 18, _ => 16 };
        try { panel.Margin = new Thickness(12, top, right, 0); LogoMod.Log($"inline: {kind} margin top={top} right={right}"); }
        catch (Exception ex) { LogoMod.Log("inline: margin failed " + ex.Message); }
        try { panel.VerticalAlignment = VerticalAlignment.Top; } catch { }
        grid.Children.Add(panel);
        Grid.SetRow(panel, row);
        LogoMod.Log($"home: panel attached to {kind} existing row {row}");
    }

    // 面板

    private static StackPanel? _cpuPanel, _gpuPanel, _fanPanel;

    // 开关用页面自身的品牌紫，其余保持紫灰中性色。
    private static readonly Windows.UI.Color ColLabel = Windows.UI.Color.FromArgb(0xFF, 0x8F, 0x8A, 0x9B); // 标签（紫灰，压过标题）
    private static readonly Windows.UI.Color ColValue = Windows.UI.Color.FromArgb(0xFF, 0xB4, 0xAF, 0xC2); // 数值（比宿主 #A6A6A8 略亮）
    private static readonly Windows.UI.Color ColWarn = Windows.UI.Color.FromArgb(0xFF, 0xD3, 0xA8, 0x62); // 警示（低饱和琥珀）
    private static readonly Windows.UI.Color ColSwitchOn = Windows.UI.Color.FromArgb(0xFF, 0x5E, 0x5A, 0xE4); // 厂商开关紫（设置页取色，全应用同一个"开"色）
    private static readonly Windows.UI.Color ColTrackOff = Windows.UI.Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF);
    private static readonly Windows.UI.Color ColEdgeOff = Windows.UI.Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF);
    private static readonly Windows.UI.Color ColKnobOff = Windows.UI.Color.FromArgb(0xFF, 0x9A, 0x94, 0xA6);
    private static readonly Windows.UI.Color ColKnobOn = Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);

    private const double RowGap = 6;      // 行距（4px 网格，向宿主监控行的节奏靠）
    private const double GroupGap = 12;   // 组间距：开关组 / 数值组之间
    private const double PadV = 2;        // 标签行内上下留白
    private const double WMinus = 22;   // −/+ 列宽
    private const double SwitchGap = 8;   // 数值列与开关之间的缝

    /// <summary>本轮面板里每一行的（标签, 控件簇），供 NewPanel 统一挂对齐逻辑。</summary>
    private static readonly List<(TextBlock Label, StackPanel Cluster)> RowParts = new();

    /// <summary>标签宽度用面板宽计算；行宽受内容反向影响，用行宽会自我放大。</summary>
    private static StackPanel NewPanel(string title, List<FrameworkElement> rows)
    {
        var panel = new StackPanel();
        try { panel.Margin = new Thickness(12, 0, 26, 0); } catch { }
        foreach (var r in rows) panel.Children.Add(r);

        foreach (var (label, cluster) in RowParts)
        {
            var lb = label;
            var cl = cluster;
            Syncs.Add(() =>
            {
                try
                {
                    double pw = panel.ActualWidth, cw = cl.ActualWidth;
                    if (pw <= 0 || cw <= 0) return;
                    double target = pw - cw;
                    if (target < 0) target = 0;
                    double cur = lb.Width;
                    if (double.IsNaN(cur) || Math.Abs(cur - target) > 0.5) lb.Width = target;
                }
                catch { }
            });
        }
        RowParts.Clear();
        return panel;
    }

    /// <summary>一行 = 标签 + 控件簇；标签宽度 = 面板宽 − 簇宽。</summary>
    private static StackPanel MakeRow(string label, out StackPanel cluster, double gap)
    {
        var row = new StackPanel();
        try { row.Orientation = Orientation.Horizontal; } catch { }
        try { row.Margin = new Thickness(0, 0, 0, gap); } catch { }

        var lb = new TextBlock { Text = label, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        try { lb.Padding = new Thickness(0, PadV, 12, PadV); } catch { }
        TrySetForeground(lb, ColLabel);

        cluster = new StackPanel();
        try { cluster.Orientation = Orientation.Horizontal; } catch { }
        try { cluster.VerticalAlignment = VerticalAlignment.Center; } catch { }

        row.Children.Add(lb);
        row.Children.Add(cluster);
        RowParts.Add((lb, cluster));
        return row;
    }

    private static void TrySetForeground(TextBlock tb, Windows.UI.Color c)
    {
        try { tb.Foreground = new SolidColorBrush(c); } catch { }
    }

    /// <summary>数值文字，与宿主监控同字号。</summary>
    private static TextBlock NewValueText(string text)
    {
        var tb = new TextBlock { Text = text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        try { tb.Padding = new Thickness(3, 0, 3, 0); } catch { }
        TrySetForeground(tb, ColValue);
        return tb;
    }

    /// <summary>定宽 −/+ 步进按钮，整格可点。</summary>
    private static TextBlock NewStepButton(string glyph, Action onClick)
    {
        var tb = new TextBlock { Text = glyph, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        TrySetW(tb, WMinus);
        TrySetForeground(tb, ColLabel);
        tb.Tapped += (s, e) => { try { onClick(); } catch { } };
        return tb;
    }

    /// <summary>下拉三角用 Path.Fill：宿主投影没有 Path.Stroke setter。</summary>
    private static Path MakeCaret()
    {
        var p = new Path { Width = 7, Height = 4, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
        try { p.Margin = new Thickness(7, 1, 0, 0); } catch { }
        try
        {
            var fig = new PathFigure { StartPoint = new Point(0, 0) };
            fig.Segments.Add(new LineSegment { Point = new Point(7, 0) });
            fig.Segments.Add(new LineSegment { Point = new Point(3.5, 3.6) });
            try { fig.IsClosed = true; } catch { }
            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            p.Data = geo;
        }
        catch { }
        TrySetFill(p, ColLabel);
        return p;
    }

    private static void BuildPanel(string kind)
    {
        BuildPanelsOnce();
    }

    private static bool _panelsBuilt;

    /// <summary>三个面板只建一次（控件引用供 UI tick 回填；页面重建时复用）。</summary>
    private static void BuildPanelsOnce()
    {
        if (_panelsBuilt) return;
        _panelsBuilt = true;
        try { _cpuPanel = BuildCpuPanel(); LogoMod.Log("cpu panel built"); } catch (Exception ex) { LogoMod.Log("cpu panel: " + ex.Message); }
        try { _gpuPanel = BuildGpuPanel(); LogoMod.Log("gpu panel built"); } catch (Exception ex) { LogoMod.Log("gpu panel: " + ex.Message); }
        try { _fanPanel = BuildFanPanel(); LogoMod.Log("fan panel built"); } catch (Exception ex) { LogoMod.Log("fan panel: " + ex.Message); }
    }

    // CPU 面板

    private static StackPanel BuildCpuPanel()
    {
        var rows = new List<FrameworkElement>();
        Syncs.Clear();

        // 组一：开关型（睿频 / 电源管理）
        // 「睿频」原来是「关闭睿频 + 已开启」双重否定：开关亮着反而代表睿频被关。
        // 现在开关=睿频本身，get/set 在 UI 层取反，桥接协议（On = 睿频启用）不变。
        rows.Add(ToggleRow("睿频", () => !State.TurboOff,
            on => Publish("TURBO", $",\"On\":{(on ? "true" : "false")}"), GroupGap));

        rows.Add(CycleRow("电源管理", new[] { "高性能", "平衡" },
            () => State.PowerPlanHigh ? 0 : 1,
            i => Publish("POWER_PLAN", $",\"High\":{(i == 0 ? "true" : "false")}"), GroupGap));

        // 组二：数值型（功耗墙 / 频率上限 / 温度墙），单位随行显示
        rows.Add(StepperRow("长时功耗 PL1", 15, 120, 1, () => State.Spl,
            v => Publish("SPL", $",\"Watts\":{v},\"Enabled\":{B(State.Pl1En)}"), "W",
            () => State.Pl1En, on => { State.Pl1En = on; Publish("SPL", $",\"Watts\":{State.Spl},\"Enabled\":{B(on)}"); }, RowGap));
        rows.Add(StepperRow("短时功耗 PL2", 15, 130, 1, () => State.Sppt,
            v => Publish("SPPT", $",\"Watts\":{v},\"Enabled\":{B(State.Pl2En)}"), "W",
            () => State.Pl2En, on => { State.Pl2En = on; Publish("SPPT", $",\"Watts\":{State.Sppt},\"Enabled\":{B(on)}"); }, RowGap));

        // 频率上限取代原来的降压步数。
        rows.Add(StepperRow("频率上限", 1200, Math.Max(5200, State.CpuNominalMhz), 100, () => State.FreqLimit,
            v => Publish("FREQ_LIMIT", $",\"Mhz\":{v},\"Enabled\":{B(State.FreqLimitEn)}"), "MHz",
            () => State.FreqLimitEn, on => { State.FreqLimitEn = on; Publish("FREQ_LIMIT", $",\"Mhz\":{State.FreqLimit},\"Enabled\":{B(on)}"); }, RowGap));

        // 温度墙在 CPU 卡（TCC 目标温度）。
        rows.Add(StepperRow("温度墙", 40, 110, 1, () => State.TempWall,
            v => Publish("TEMP_WALL", $",\"Value\":{v},\"Enabled\":{B(State.TempWallEn)}"), "°C",
            () => State.TempWallEn, on => { State.TempWallEn = on; Publish("TEMP_WALL", $",\"Value\":{State.TempWall},\"Enabled\":{B(on)}"); }, 0));

        // 曲线行已移除：卡片高度不够。
        _cpuChartPath = null;

        return NewPanel("处理器", rows);
    }

    // GPU 面板

    private static StackPanel BuildGpuPanel()
    {
        var rows = new List<FrameworkElement>();

        rows.Add(ToggleRow("显卡超频", () => State.GpuOcOn, on => Publish("GPU_OC", $",\"On\":{(on ? "true" : "false")}"), GroupGap));
        rows.Add(StepperRow("核心偏移", 0, 250, 10, () => State.GpuCoreOffset,
            v => Publish("GPU_CORE_OFFSET", $",\"Mhz\":{v},\"Enabled\":{B(State.CoreEn)}"), "MHz",
            () => State.CoreEn, on => { State.CoreEn = on; Publish("GPU_CORE_OFFSET", $",\"Mhz\":{State.GpuCoreOffset},\"Enabled\":{B(on)}"); }, RowGap));
        rows.Add(StepperRow("显存偏移", 0, 1000, 50, () => State.GpuMemOffset,
            v => Publish("GPU_MEM_OFFSET", $",\"Mhz\":{v},\"Enabled\":{B(State.MemEn)}"), "MHz",
            () => State.MemEn, on => { State.MemEn = on; Publish("GPU_MEM_OFFSET", $",\"Mhz\":{State.GpuMemOffset},\"Enabled\":{B(on)}"); }, GroupGap));

        // 「频率锁定」与「锁定值」是一件事的两行：开关管启停，数值管目标。
        rows.Add(ToggleRow("频率锁定", () => State.GpuLockOn, on => Publish("GPU_LOCK", $",\"On\":{(on ? "true" : "false")}"), RowGap));
        rows.Add(StepperRow("锁定值", 210, 3105, 15, () => State.GpuLockMhz,
            v => Publish("GPU_LOCK_MHZ", $",\"Mhz\":{v},\"Enabled\":{B(State.LockEn)}"), "MHz",
            () => State.LockEn, on => { State.LockEn = on; Publish("GPU_LOCK_MHZ", $",\"Mhz\":{State.GpuLockMhz},\"Enabled\":{B(on)}"); }, 0));

        _gpuChartPath = null;

        return NewPanel("显卡", rows);
    }

    // 风扇面板：自定义转速上限

    private static TextBlock? _fanWarnText;

    private static StackPanel BuildFanPanel()
    {
        var rows = new List<FrameworkElement>();

        // 自定义风扇转速（0-7000，步进 100；>5800 走风险提示）
        rows.Add(StepperRow("转速上限", 0, 7000, 100,
            () => State.FanMaxRpm, v => Publish("MAX_FAN", $",\"Value\":{v},\"Enabled\":{B(State.FanRpmEn)}"), "RPM",
            () => State.FanRpmEn, on => { State.FanRpmEn = on; Publish("MAX_FAN", $",\"Value\":{State.FanMaxRpm},\"Enabled\":{B(on)}"); }, RowGap));

        // 超转提示，超过 5800 RPM 时显示。
        _fanWarnText = new TextBlock
        {
            Text = "超过 5800 RPM 有超转风险",
            FontSize = 12,
            Opacity = 0,
        };
        try { _fanWarnText.Margin = new Thickness(0, -2, 0, 0); } catch { }
        TrySetForeground(_fanWarnText, ColWarn);
        rows.Add(_fanWarnText);
        Syncs.Add(() => { if (_fanWarnText != null) TrySetOpacity(_fanWarnText, State.FanMaxRpm > 5800 ? 1.0 : 0.0); });

        return NewPanel("风扇", rows);
    }

    private static void TrySetOpacity(FrameworkElement el, double o)
    {
        try { el.Opacity = o; } catch { }
    }

    // 宿主投影缺少富控件构造器，直接使用自绘开关与文本步进。

    /// <summary>开关行：行尾一枚自绘开关，状态即语义（不再有「已开启」文字）。</summary>
    private static FrameworkElement ToggleRow(string label, Func<bool> get, Action<bool> set, double gap)
    {
        var row = MakeRow(label, out var cluster, gap);
        AddEnableSwitch(cluster, get, set);
        return row;
    }

    /// <summary>循环行：数值 + 一撇下拉暗示，整行可点。</summary>
    private static FrameworkElement CycleRow(string label, string[] options, Func<int> get, Action<int> set, double gap)
    {
        var row = MakeRow(label, out var cluster, gap);
        var val = NewValueText("");
        val.Tapped += (s, e) =>
        {
            try { LogoMod.Log("tap cycle: " + label); set((get() + 1) % options.Length); }
            catch (Exception ex) { LogoMod.Log("tap cycle err: " + ex.Message); }
        };
        Syncs.Add(() => TrySetText(val, options[Math.Clamp(get(), 0, options.Length - 1)]));
        cluster.Children.Add(val);
        cluster.Children.Add(MakeCaret());
        LogoMod.Log("control: 循环 (" + label + ")");
        return row;
    }

    /// <summary>步进行：[−] 数值 [+]，行尾可挂启用开关。</summary>
    private static FrameworkElement StepperRow(string label, int min, int max, int step,
        Func<int> get, Action<int> set, string unit, Func<bool>? getEn, Action<bool>? setEn, double gap)
    {
        var row = MakeRow(label, out var cluster, gap);

        var val = NewValueText("");
        var minus = NewStepButton("−", () =>
        {
            if (getEn != null && !getEn()) return;
            LogoMod.Log("tap minus: " + label);
            set(Math.Max(min, get() - step));
        });
        var plus = NewStepButton("+", () =>
        {
            if (getEn != null && !getEn()) return;
            LogoMod.Log("tap plus: " + label);
            set(Math.Min(max, get() + step));
        });

        AttachTapEdit(val, get, set, min, max, getEn); // 点数值直接编辑
        Syncs.Add(() =>
        {
            TrySetText(val, FormatVal(get(), unit));
            if (getEn != null) TrySetOpacity(val, getEn() ? 1.0 : 0.45);
        });

        cluster.Children.Add(minus);
        cluster.Children.Add(val);
        cluster.Children.Add(plus);
        AddEnableSwitch(cluster, getEn, setEn);
        LogoMod.Log("control: 步进 (" + label + ")");
        return row;
    }

    private static string B(bool v) => v ? "true" : "false";

    /// <summary>行尾开关：Canvas + Path 自绘；Path 不可用时降级为 ● 文字点。</summary>
    private static void AddEnableSwitch(StackPanel cluster, Func<bool>? getEn, Action<bool>? setEn)
    {
        if (getEn == null || setEn == null) return;

        SwitchUi? ui = null;
        try { ui = BuildSwitchUi(); }
        catch (Exception ex) { LogoMod.Log("switch: 自绘开关不可用，降级文字点: " + ex.Message); ui = null; }

        if (ui == null)
        {
            var dot = new TextBlock { Text = "", FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            try { dot.Padding = new Thickness(10, 0, 0, 0); } catch { }
            dot.Tapped += (s2, e) =>
            {
                try { bool on = !getEn(); LogoMod.Log("tap enable -> " + (on ? "on" : "off")); setEn(on); }
                catch (Exception ex) { LogoMod.Log("tap enable err: " + ex.Message); }
            };
            Syncs.Add(() =>
            {
                bool on = getEn();
                TrySetText(dot, on ? "●" : "○");
                TrySetForeground(dot, on ? ColSwitchOn : ColKnobOff);
            });
            cluster.Children.Add(dot);
            return;
        }

        var root = ui.Root;
        try { root.Margin = new Thickness(SwitchGap, 0, 0, 0); } catch { }
        root.Tapped += (s2, e) =>
        {
            try
            {
                bool on = !getEn();
                LogoMod.Log("tap enable -> " + (on ? "on" : "off"));
                ui.Apply(on);      // 立即视觉反馈（不等遥测回传）
                setEn(on);
            }
            catch (Exception ex) { LogoMod.Log("tap enable err: " + ex.Message); }
        };
        Syncs.Add(() => ui.Apply(getEn()));
        ui.Apply(getEn());
        cluster.Children.Add(root);
        LogoMod.Log("control: 开关已挂载（Canvas 自绘）");
    }

    private sealed class SwitchUi
    {
        public FrameworkElement Root = null!;
        public Action<bool> Apply = _ => { };
    }

    /// <summary>给设置页复用同一枚开关，避免两个页面各画一套。
    /// 宿主投影下 Path/Canvas 若不可用则返回 null，调用方自行降级。</summary>
    internal static FrameworkElement? NewSwitch(bool on, out Action<bool> apply)
    {
        apply = _ => { };
        try
        {
            var ui = BuildSwitchUi();
            ui.Apply(on);
            apply = v => ui.Apply(v);
            return ui.Root;
        }
        catch (Exception ex)
        {
            try { LogoMod.Log("switch: 复用失败 " + ex.Message); } catch { }
            return null;
        }
    }

    /// <summary>圆角矩形采样点（每角 seg 段折线拟合，屏幕坐标 y 向下）。</summary>
    private static List<Point> RoundRectPoints(double x, double y, double w, double h, double r, int seg)
    {
        var pts = new List<Point>();
        double[,] corners =
        {
            { x + w - r, y + r, -90 },      // 右上
            { x + w - r, y + h - r, 0 },    // 右下
            { x + r, y + h - r, 90 },       // 左下
            { x + r, y + r, 180 }           // 左上
        };
        for (int c = 0; c < 4; c++)
        {
            for (int i = 0; i <= seg; i++)
            {
                double ang = (corners[c, 2] + 90.0 * i / seg) * Math.PI / 180.0;
                pts.Add(new Point(corners[c, 0] + r * Math.Cos(ang), corners[c, 1] + r * Math.Sin(ang)));
            }
        }
        return pts;
    }

    /// <summary>隔离：用 Path+PathGeometry+LineSegment（白名单 API）画圆角胶囊/圆形。</summary>
    private static Path? TryMakePill(double w, double h, Windows.UI.Color color)
    {
        try
        {
            var fig = new PathFigure();
            var pts = RoundRectPoints(0, 0, w, h, Math.Min(h / 2.0, w / 2.0), 6);
            fig.StartPoint = pts[0];
            for (int i = 1; i < pts.Count; i++)
                fig.Segments.Add(new LineSegment { Point = pts[i] });
            try { fig.IsClosed = true; } catch { }
            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            var path = new Path { Data = geo };
            TrySetFill(path, color);
            return path;
        }
        catch (Exception ex)
        {
            LogoMod.Log("switch: Path 开关不可用: " + ex.Message);
            return null;
        }
    }

    /// <summary>隔离：Path.Fill 赋值（Fill setter 若被裁只丢颜色不炸）。</summary>
    private static void TrySetFill(Path path, Windows.UI.Color color)
    {
        try { path.Fill = new SolidColorBrush(color); } catch { }
    }

    /// <summary>隔离：Path.Stroke 赋值（同 Fill，缺成员时只丢描边不炸）。</summary>
    private static void TrySetStroke(Path path, Windows.UI.Color color)
    {
        try { path.Stroke = new SolidColorBrush(color); } catch { }
    }

    /// <summary>自绘开关：轨道胶囊 + 滑块圆点，按状态换色。</summary>
    private static SwitchUi BuildSwitchUi()
    {
        const double W = 44, H = 26;
        var canvas = new Canvas();
        TrySetW(canvas, W);
        try { canvas.Height = H; } catch { }

        var track = TryMakePill(40, 22, ColTrackOff);
        if (track == null) throw new InvalidOperationException("track null");
        var knob = TryMakePill(16, 16, ColKnobOff);
        if (knob == null) throw new InvalidOperationException("knob null");
        try { track.StrokeThickness = 1; } catch { }
        TrySetStroke(track, ColEdgeOff);

        try { Canvas.SetLeft(track, 2); Canvas.SetTop(track, 2); } catch { }
        try { Canvas.SetTop(knob, 5); Canvas.SetLeft(knob, 4); } catch { }
        canvas.Children.Add(track);
        canvas.Children.Add(knob);

        var ui = new SwitchUi { Root = canvas };
        ui.Apply = on =>
        {
            TrySetFill(track, on ? ColSwitchOn : ColTrackOff);
            TrySetStroke(track, on ? ColSwitchOn : ColEdgeOff);
            TrySetFill(knob, on ? ColKnobOn : ColKnobOff);
            try { Canvas.SetLeft(knob, on ? 24 : 4); } catch { }
        };
        return ui;
    }

    // 数值点击编辑（点数值 → 内联 TextBox → 失焦提交）

    /// <summary>点数值文本：原位换成 TextBox，失焦时解析并提交（Clamp min/max）。
    /// TextBox/FocusState 若被宿主投影裁剪，仅本编辑功能不可用，不影响其它控制。</summary>
    private static void AttachTapEdit(TextBlock val, Func<int> get, Action<int> set, int min, int max, Func<bool>? getEn = null)
    {
        val.Tapped += (s, e) =>
        {
            try { if (getEn != null && !getEn()) return; ShowInlineEditor(val, get, set, min, max); }
            catch (Exception ex) { LogoMod.Log("edit open err: " + ex.Message); }
        };
    }

    /// <summary>隔离：全反射操作 TextBox（设值/宽度/焦点/失焦提交），编译期无 TextBox 引用。</summary>
    private static void ShowInlineEditor(TextBlock val, Func<int> get, Action<int> set, int min, int max)
    {
        if (val.Parent is not StackPanel row) return;
        int idx = row.Children.IndexOf(val);
        if (idx < 0) return;
        var box = TryCreateTextBox();
        if (box is null) return;
        var bt = box.GetType();
        bt.GetProperty("Text")!.SetValue(box, get().ToString());
        bt.GetProperty("Width")!.SetValue(box, 70.0);
        row.Children.RemoveAt(idx);
        row.Children.Insert(idx, (UIElement)box);
        LogoMod.Log("edit open");

        // 提交：失焦时解析并写回，再把原 TextBlock 换回来
        Action commitAction = () =>
        {
            try
            {
                var text = (string)(bt.GetProperty("Text")!.GetValue(box) ?? "");
                if (int.TryParse(text.Trim(), out var n)) set(Math.Clamp(n, min, max));
                else LogoMod.Log("edit: invalid '" + text + "'");
            }
            catch (Exception ex) { LogoMod.Log("edit commit err: " + ex.Message); }
            try
            {
                int i = row.Children.IndexOf((UIElement)box);
                if (i >= 0) row.Children.RemoveAt(i);
                if (!row.Children.Contains(val)) row.Children.Insert(Math.Min(i, row.Children.Count), val);
            }
            catch (Exception ex) { LogoMod.Log("edit swapback err: " + ex.Message); }
        };

        // LostFocus += commit：WinRT 事件是 2 参 TypedEventHandler，
        // 用静态 (object,object) 处理器 + 路由表转发（Action 直接 CreateDelegate 签名不符）
        try
        {
            CommitMap[box] = commitAction;
            var evt = bt.GetEvent("LostFocus");
            var mi = typeof(HomeMod).GetMethod("EditLostFocusHandler",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var handler = Delegate.CreateDelegate(evt.EventHandlerType, null, mi);
            evt.AddEventHandler(box, handler);
        }
        catch (Exception ex) { LogoMod.Log("edit: LostFocus hook " + ex.Message); }

        // 拉起键盘焦点
        try
        {
            // Focus 是方法不是属性；先找带一个参数的重载，再退到无参
            var mi = (System.Reflection.MethodInfo?)null;
            foreach (var m in bt.GetMethods())
                if (m.Name == "Focus" && m.GetParameters().Length == 1) { mi = m; break; }
            if (mi != null && mi.GetParameters().Length > 0)
            {
                var p0 = mi.GetParameters()[0];
                var fsEnum = Enum.Parse(p0.ParameterType, "Programmatic");
                mi.Invoke(box, new object[] { fsEnum });
            }
            else
            {
                mi?.Invoke(box, null);
            }
        }
        catch (Exception ex) { LogoMod.Log("edit: focus " + ex.Message); }
    }

    /// <summary>隔离：反射创建 TextBox（宿主投影裁掉 Windows.UI.Xaml.Controls 编译期命名空间）。
    /// 失败返回 null（编辑功能不可用，不影响其它控制）。</summary>
    private static object? TryCreateTextBox()
    {
        try
        {
            Type abi = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types = null;
                try { types = asm.GetTypes(); }
                catch (Exception ex2)
                {
                    // 不能引用 ReflectionTypeLoadException 类型本身（JIT 解析失败），反射取 Types
                    try { types = ex2.GetType().GetProperty("Types")?.GetValue(ex2) as Type[]; } catch { }
                }
                if (types == null) continue;
                foreach (var ty in types)
                {
                    if (ty == null || ty.Name != "TextBox") continue;
                    if (ty.Namespace != null && ty.Namespace.StartsWith("ABI.")) { abi = ty; break; }
                }
                if (abi != null) break;
            }
            if (abi == null) { LogoMod.Log("edit: ABI TextBox missing"); return null; }
            // 投影类型无公共 ctor、宿主 WinRT.Runtime 也无托管 ActivateInstance
            // → Win32 RoGetActivationFactory + IActivationFactory vtable slot6 激活
            var instPtr = RoActivate("Microsoft.UI.Xaml.Controls.TextBox");
            if (instPtr == IntPtr.Zero) { LogoMod.Log("edit: RoActivate failed"); return null; }
            foreach (var m in abi.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                if (m.Name == "FromAbi" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(IntPtr))
                {
                    var boxed = m.Invoke(null, new object[] { instPtr });
                    LogoMod.Log("edit: FromAbi OK -> " + (boxed == null ? "null" : boxed.GetType().FullName));
                    return boxed;
                }
            LogoMod.Log("edit: FromAbi not found");
            return null;
        }
        catch (Exception ex) { LogoMod.Log("edit: TextBox scan " + ex.Message); return null; }
    }

    [System.Runtime.InteropServices.DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int WindowsCreateString(string src, int length, out IntPtr hstring);

    [System.Runtime.InteropServices.DllImport("combase.dll", CallingConvention = System.Runtime.InteropServices.CallingConvention.StdCall)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);


    /// <summary>RoGetActivationFactory + IActivationFactory::ActivateInstance（vtable 槽 6）。
    /// 宿主裁掉了 Marshal.ReadIntPtr/GetDelegateForFunctionPointer，改用 unsafe 函数指针。</summary>
    private static unsafe IntPtr RoActivate(string className)
    {
        try
        {
            if (WindowsCreateString(className, className.Length, out var h) != 0)
            {
                LogoMod.Log("edit: WindowsCreateString failed");
                return IntPtr.Zero;
            }
            // 必须请求 IActivationFactory：请求 IInspectable 拿到的是 IInspectable 接口指针，
            // 其 vtable 槽 6 不是 ActivateInstance（踩内存返回指针值）
            var iid = new Guid(0x00000035, 0x0000, 0x0000, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46); // WinRT.Runtime3 的 IID_IActivationFactory
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("WinRT.ActivationFactory");
                    var vft = t != null ? t.GetNestedType("Vftbl") : null;
                    if (vft == null) continue;
                    var ffi = vft.GetField("PIID", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                    if (ffi != null) { iid = (Guid)ffi.GetValue(null); LogoMod.Log("edit: PIID=" + iid); break; }
                    var ppi = vft.GetProperty("PIID", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                    if (ppi != null) { iid = (Guid)ppi.GetValue(null); LogoMod.Log("edit: PIID=" + iid); break; }
                }
            }
            catch { }
            int hr = RoGetActivationFactory(h, ref iid, out var pf);
            if (hr != 0 || pf == IntPtr.Zero)
            {
                LogoMod.Log("edit: RoGetActivationFactory hr=0x" + hr.ToString("X"));
                return IntPtr.Zero;
            }
            IntPtr vtbl = *(IntPtr*)pf;          // vtable 指针
            IntPtr slot = ((IntPtr*)vtbl)[6];    // ActivateInstance
            LogoMod.Log("edit: pf=0x" + ((long)pf).ToString("X") + " vtbl=0x" + ((long)vtbl).ToString("X") + " slot6=0x" + ((long)slot).ToString("X"));
            var act = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)slot;
            IntPtr inst = IntPtr.Zero;
            hr = act(pf, &inst);
            LogoMod.Log("edit: ActivateInstance hr=0x" + hr.ToString("X") + " inst=0x" + ((long)inst).ToString("X"));
            return hr == 0 ? inst : IntPtr.Zero;
        }
        catch (Exception ex) { LogoMod.Log("edit: RoActivate exc " + ex.Message); return IntPtr.Zero; }
    }

    private static readonly System.Collections.Generic.Dictionary<object, Action> CommitMap
        = new System.Collections.Generic.Dictionary<object, Action>();

    private static void EditLostFocusHandler(object sender, object e)
    {
        try
        {
            if (sender != null && CommitMap.TryGetValue(sender, out var a))
            {
                CommitMap.Remove(sender);
                a();
            }
        }
        catch (Exception ex) { LogoMod.Log("edit: route " + ex.Message); }
    }

    /// <summary>数值与单位之间留一个空格。</summary>
    private static string FormatVal(double v, string unit) =>
        string.IsNullOrEmpty(unit) ? $"{v:0}" : $"{v:0} {unit}";

    // 图表（RadarMap 同款画法）

    private static Path NewChart(Windows.UI.Color color)
    {
        var p = new Path
        {
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 1.5,
            Height = 48,
            Data = new PathGeometry()
        };
        TrySetW(p, 260);
        p.Margin = new Thickness(4);
        return p;
    }

    /// <summary>图表行：Path 直接入列（宿主没有 Border.Child setter）。</summary>
    private static FrameworkElement ChartBox(Path chart)
    {
        return chart;
    }

    private static void DrawChart(Path? path, List<double> data)
    {
        try
        {
            if (path is null || data.Count < 2) return;
            const double w = 252, h = 44;
            // LINQ Min/Max 也被裁剪（实测）——手写循环
            double min = data[0], max = data[0];
            for (int i = 1; i < data.Count; i++)
            {
                if (data[i] < min) min = data[i];
                if (data[i] > max) max = data[i];
            }
            if (max - min < 1) { min -= 1; max += 1; }
            var fig = new PathFigure { StartPoint = new Point(0, h - (data[0] - min) / (max - min) * h) };
            for (int i = 1; i < data.Count; i++)
            {
                double x = i / (double)(HistoryLen - 1) * w;
                double y = h - (data[i] - min) / (max - min) * h;
                fig.Segments.Add(new LineSegment { Point = new Point(x, y) });
            }
            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            path.Data = geo;
        }
        catch (Exception ex) { LogoMod.Log("chart: " + ex.Message); }
    }

    // 危险 setter 独立方法，避免 JIT 失败拖垮调用方

    private static void TrySetW(FrameworkElement e, double w) { try { e.Width = w; } catch { } }
    private static void TrySetText(TextBlock tb, string text) { try { tb.Text = text; } catch { } }

    // MQTT

    private static void StartMqtt()
    {
        if (_mqttStarted) return;
        _mqttStarted = true;
        _ = Task.Run(() => { while (true) { try { MqttLoop(); } catch (Exception ex) { LogoMod.Log("mqtt loop: " + ex.Message); } System.Threading.Thread.Sleep(5000); } });
    }

    /// <summary>断线自动重连（桥接服务重启会杀连接，旧版只连一次）。每 5 秒重建客户端。</summary>
    private static void MqttLoop()
    {
        var client = new MqttClient("127.0.0.1", 13688, false, null, null, MqttSslProtocols.None);
        _mqtt = client;
        client.MqttMsgPublishReceived += (s, e) =>
        {
            try
            {
                // 遥报频繁，每个 topic 只记首条。
                if (_seenTopics.Add(e.Topic)) LogoMod.Log("mqtt rx: " + e.Topic + " (first)");
                OnMessage(e.Topic, Encoding.UTF8.GetString(e.Message));
            }
            catch (Exception ex) { LogoMod.Log("mqtt rx err: " + ex.Message); }
        };
        client.MqttMsgSubscribed += (s, e) =>
        {
            try { LogoMod.Log("mqtt suback received"); } catch { }
        };
        client.ConnectionClosed += (s, e) =>
        {
            try { LogoMod.Log("mqtt closed: " + e); } catch { }
        };
        client.Connect("HomeMod_" + Guid.NewGuid().ToString("N"),
            "UWPClient_User_5", "UWPClient_Pwd888881772688_5", false, 1);
        client.Subscribe(
            new[] { "JiaoLong/HomeStatus", "System/CpuInfo", "System/GpuInfo", "System/FanInfo" },
            new byte[] { 1, 1, 1, 1 });
        PublishRaw("""{"Action":"GETSTATUS"}""");
        LogoMod.Log("mqtt: connected + subscribed");
        // 阻塞至断开，然后由外层循环重连
        while (client.IsConnected) System.Threading.Thread.Sleep(1000);
        LogoMod.Log("mqtt: disconnected, reconnect in 5s");
    }

    private static void PublishRaw(string json)
    {
        try
        {
            if (_mqtt?.IsConnected != true) { LogoMod.Log("pub skip (not connected)"); return; }
            _mqtt.Publish("JiaoLong/HomeControl", Encoding.UTF8.GetBytes(json), 2, false);
            LogoMod.Log("pub " + json);
        }
        catch (Exception ex) { LogoMod.Log("pub failed: " + ex.Message); }
    }

    private static void Publish(string action, string extra = "")
    {
        PublishRaw("{\"Action\":\"" + action + "\"" + extra + "}");
    }

    // 设置页「开机自启动」共用这条 HomeControl 通道：命令发给桥接，状态由 HomeStatus 回发。

    internal static bool GetStartupEnabled()
    {
        lock (StateLock) return State.StartupEn;
    }

    internal static void RequestStartup(bool on, string command)
    {
        var json = "{\"Action\":\"STARTUP_SET\",\"On\":" + (on ? "true" : "false")
                 + ",\"Command\":\"" + JsonEscape(command) + "\"}";
        PublishRaw(json);
    }

    private static string JsonEscape(string s) =>
        (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static void OnMessage(string topic, string json)
    {
        try
        {
            lock (StateLock)
            {
                switch (topic)
                {
                    case "JiaoLong/HomeStatus":
                        State.TurboOff = GetBool(json, "TurboOff");
                        State.PowerPlanHigh = GetBool(json, "PowerPlanHigh", true);
                        State.UndervoltSteps = GetInt(json, "UndervoltSteps");
                        State.Spl = GetInt(json, "Spl", 85);
                        State.Sppt = GetInt(json, "Sppt", 120);
                        State.CpuCores = GetInt(json, "CpuCores", 8);
                        State.CpuThreads = GetInt(json, "CpuThreads", 16);
                        State.GpuOcOn = GetBool(json, "GpuOcOn");
                        State.GpuCoreOffset = GetInt(json, "GpuCoreOffset");
                        State.GpuMemOffset = GetInt(json, "GpuMemOffset");
                        State.GpuLockOn = GetBool(json, "GpuLockOn");
                        State.GpuLockMhz = GetInt(json, "GpuLockMhz", 2100);
                        State.GpuLockSupported = GetBool(json, "GpuLockSupported");
                        State.FanMaxRpm = GetInt(json, "FanMaxRpm", 0);
                        State.TempWall = GetInt(json, "TempWall", 95);
                        State.CpuNominalMhz = GetInt(json, "CpuNominalMhz", 3600);
                        var fl = GetInt(json, "FreqLimit", -1);   // -1 = 后端未限制（保留本地值供再启用）
                        if (fl > 0) State.FreqLimit = fl;
                        State.Pl1En = GetBool(json, "Pl1Enabled", true);
                        State.Pl2En = GetBool(json, "Pl2Enabled", true);
                        State.UvEn = GetBool(json, "UndervoltEnabled", true);
                        State.CoreEn = GetBool(json, "GpuCoreOffsetEnabled", true);
                        State.MemEn = GetBool(json, "GpuMemOffsetEnabled", true);
                        State.LockEn = GetBool(json, "GpuLockMhzEnabled", true);
                        State.FanRpmEn = GetBool(json, "FanMaxRpmEnabled", true);
                        State.TempWallEn = GetBool(json, "TempWallEnabled", true);
                        State.FreqLimitEn = GetBool(json, "FreqLimitEnabled", false);
                        State.StartupEn = GetBool(json, "StartupEnabled");
                        var range = GetArrayRange(json, "GpuLockClocks");
                        if (range.HasValue)
                        {
                            State.GpuLockMin = range.Value.Min;
                            State.GpuLockMax = range.Value.Max;
                        }
                        LogoMod.Log("mqtt: HomeStatus applied (turboOff=" + State.TurboOff + " spl=" + State.Spl + " lock=" + State.GpuLockSupported + ")");
                        break;
                    case "System/CpuInfo":
                        {
                            var f = GetStr(json, "CpuFrequency");
                            if (double.TryParse(f, NumberStyles.Any, CultureInfo.InvariantCulture, out var cf) && cf > 0)
                            {
                                CpuFreqHistory.Add(cf);
                                if (CpuFreqHistory.Count > HistoryLen) CpuFreqHistory.RemoveAt(0);
                            }
                        }
                        break;
                    case "System/GpuInfo":
                        {
                            var f = GetStr(json, "GpuCoreFreq");
                            if (double.TryParse(f, NumberStyles.Any, CultureInfo.InvariantCulture, out var gf) && gf > 0)
                            {
                                GpuFreqHistory.Add(gf);
                                if (GpuFreqHistory.Count > HistoryLen) GpuFreqHistory.RemoveAt(0);
                            }
                        }
                        break;
                    case "System/FanInfo":
                        State.FanCpuRpm = GetStr(json, "CpuFanRpm");
                        State.FanGpuRpm = GetStr(json, "GpuFanRpm");
                        State.FanCpuDuty = GetStr(json, "CpuFanDuty");
                        State.FanGpuDuty = GetStr(json, "GpuFanDuty");
                        break;
                }
            }
        }
        catch (Exception ex) { LogoMod.Log("onmsg " + topic + ": " + ex.Message); }

        // 遥测/状态到达即调度 UI 刷新。实测 DispatcherQueueTimer.Tick 不触发
        //（标签全是冻结值），而 TryEnqueue 在白名单内；遥测每秒 4 条足够流畅。
        TryEnqueueRefresh();
    }

    private static void TryEnqueueRefresh()
    {
        try
        {
            var page = _page;
            if (page is null) return;
            if (System.Threading.Interlocked.CompareExchange(ref _refreshQueued, 1, 0) != 0) return;
            bool ok = page.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    System.Threading.Interlocked.Exchange(ref _refreshQueued, 0);
                    RefreshUi();
                }
                catch { }
            });
            if (ok && !_enqueueLogged)
            {
                _enqueueLogged = true;
                LogoMod.Log("refresh: TryEnqueue path active");
            }
            if (!ok) System.Threading.Interlocked.Exchange(ref _refreshQueued, 0);
        }
        catch { }
    }

    // 手写扁平 JSON 取值
    // 宿主裁剪了 JsonElement.TryGetProperty，
    // 而载荷全是扁平对象——自己扫描，零依赖零风险。

    private static int JsonValueStart(string json, string key)
    {
        var pat = "\"" + key + "\"";
        int i = json.IndexOf(pat, StringComparison.Ordinal);
        if (i < 0) return -1;
        i = json.IndexOf(':', i + pat.Length);
        return i < 0 ? -1 : i + 1;
    }

    private static string JsonValueAt(string json, int vstart)
    {
        while (vstart < json.Length && char.IsWhiteSpace(json[vstart])) vstart++;
        if (vstart >= json.Length) return "";
        if (json[vstart] == '"')
        {
            int end = json.IndexOf('"', vstart + 1);
            return end < 0 ? "" : json.Substring(vstart + 1, end - vstart - 1);
        }
        int e = vstart;
        while (e < json.Length && json[e] != ',' && json[e] != '}')
            e++;
        return json.Substring(vstart, e - vstart).Trim();
    }

    private static bool GetBool(string json, string key, bool fallback = false)
    {
        int i = JsonValueStart(json, key);
        if (i < 0) return fallback;
        var v = JsonValueAt(json, i);
        return v == "true" || v == "True" || v == "1";
    }

    private static int GetInt(string json, string key, int fallback = 0)
    {
        int i = JsonValueStart(json, key);
        if (i < 0) return fallback;
        var v = JsonValueAt(json, i);
        return int.TryParse(v, out var n) ? n : fallback;
    }

    private static string GetStr(string json, string key)
    {
        int i = JsonValueStart(json, key);
        if (i < 0) return "-";
        var v = JsonValueAt(json, i);
        return v.Length == 0 ? "-" : v;
    }

    /// <summary>取数字数组的首尾元素（用于 GpuLockClocks 支持频率范围）。</summary>
    private static (int Min, int Max)? GetArrayRange(string json, string key)
    {
        try
        {
            int i = JsonValueStart(json, key);
            if (i < 0) return null;
            int lb = json.IndexOf('[', i);
            if (lb < 0) return null;
            int rb = json.IndexOf(']', lb);
            if (rb < 0) return null;
            var inner = json.Substring(lb + 1, rb - lb - 1);
            if (inner.Length == 0) return null;
            var parts = inner.Split(',');
            if (!int.TryParse(parts[0].Trim(), out var first)) return null;
            if (!int.TryParse(parts[parts.Length - 1].Trim(), out var last)) return null;
            return (first, last);
        }
        catch { return null; }
    }

    // UI 定时器

    private static void StartUiTimer(Page page)
    {
        var timer = page.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.IsRepeating = true;
        timer.Tick += (s, e) =>
        {
            try { RefreshUi(); }
            catch (Exception ex) { LogoMod.Log("ui tick: " + ex.Message); }
        };
        timer.Start();
    }

    private static void RefreshUi()
    {
        // 控件回填
        foreach (var sync in Syncs)
        {
            try { sync(); } catch { }
        }

        // 图表
        List<double> cpuHist, gpuHist;
        lock (StateLock)
        {
            cpuHist = new List<double>(CpuFreqHistory);
            gpuHist = new List<double>(GpuFreqHistory);
        }
        DrawChart(_cpuChartPath, cpuHist);
        DrawChart(_gpuChartPath, gpuHist);
    }
}
