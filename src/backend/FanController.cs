namespace JiaoLongCCUBridge;

/// <summary>
/// 自定义风扇曲线/固定转速控制环：
/// - FanControlRespective=false：单曲线，CPU/GPU 取高者，双风扇同步
/// - FanControlRespective=true 且 EC 可用：CPU/GPU 独立曲线，分别写 EC 0xC83C/0xC83D
/// - 固定转速模式（主页「自定义风扇转速」开启）：EC 占空比闭环 —— 因 EC 读数是坏的，
/// 反馈用 MIFS fn13 实测转速：duty 从 100 起步，每 2s 按误差步进收敛到目标 RPM。
/// </summary>
public sealed class FanController
{
    private readonly Mifs _mifs;
    private readonly EcAccess _ec;
    private readonly StateStore _state;
    private readonly Func<uint> _gpuTempProvider;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    // duty 100 约等于 5800 RPM（本机厂商上限）
    public static byte RpmToDuty(int rpm) => (byte)Math.Clamp((int)Math.Round(rpm * 100.0 / 5800.0), 0, 100);

    /// <summary>
    /// 固定转速闭环的起始占空比。duty→RPM 曲线在本机高度非线性：固件自动 18% 就有
    /// ~3300 RPM，线性按 5800RPM=100% 估算会把 3000RPM 算成 52%（实际只需 ~26%），
    /// 起点过高导致每次开启都先狂转十几秒。这里按两段近似给初值，精度交给闭环。
    /// </summary>
    private static int SeedDuty(int rpm) =>
        rpm >= 3500
            ? (int)Math.Round(30 + (rpm - 3500) * 70.0 / 2300.0)   // 3500→30%, 5800→100%
            : (int)Math.Round(Math.Max(rpm, 0) * 30.0 / 3500.0);   // 0→0%, 3500→30%

    // 闭环参数：1% 占空比约 80~150 RPM（本机中段实测）。周期必须留出风扇机械响应
    // 时间（实测 1s 周期会把 8% 步幅推成 ±2000RPM 的等幅震荡），故沿用 2s。
    private const int RpmDeadband = 50;
    private const int MaxStepPct = 4;
    private const int MaxValidRpm = 6500;

    /// <summary>丢弃 MIFS fn13 的坏读数（0 / 7000+ 尖峰），异常时沿用上一个有效值。
    /// 不用滑动平均：2s 周期下会让反馈滞后 4s，反而助长震荡。</summary>
    private static int Sanitize(int sample, ref int lastValid)
    {
        if (sample > 0 && sample <= MaxValidRpm) { lastValid = sample; return sample; }
        return lastValid;
    }

    /// <summary>比例步进：大误差大步、小误差至少走 1%，误差在死区内不动。</summary>
    private static int StepDuty(int duty, int target, int actual)
    {
        int err = target - actual;
        if (Math.Abs(err) <= RpmDeadband) return duty;
        int step = (int)Math.Round(err / 150.0, MidpointRounding.AwayFromZero);
        step = Math.Clamp(step, -MaxStepPct, MaxStepPct);
        if (step == 0) step = Math.Sign(err);   // 兜底：原实现 err/150 整数除法在此原地卡死
        return Math.Clamp(duty + step, 5, 100);
    }

    public FanController(Mifs mifs, EcAccess ec, StateStore state, Func<uint> gpuTempProvider)
    {
        _mifs = mifs;
        _ec = ec;
        _state = state;
        _gpuTempProvider = gpuTempProvider;
    }

    public void StartIfActive()
    {
        if (_state.CustomLoopActive || FixedRpmActive) EnsureLoop();
    }

    /// <summary>固定转速模式是否激活（主页「自定义风扇转速」开启且目标 > 0）。</summary>
    public bool FixedRpmActive => _state.FanMaxRpmEnabled && _state.FanMaxRpm > 0;

    private readonly object _loopGate = new();

    public void EnsureLoop()
    {
        lock (_loopGate)
        {
            if (_cts is { IsCancellationRequested: false } && _loop is { IsCompleted: false }) return;
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var cts = _cts;
            _loop = Task.Run(() => LoopAsync(cts.Token));
        }
    }

    public void StopLoop()
    {
        lock (_loopGate) { _cts?.Cancel(); }
    }

    public byte LastCpuDuty { get; private set; }
    public byte LastGpuDuty { get; private set; }

    private static byte ApplyDutyCap(byte duty, bool enabled, int cap) =>
        enabled && cap > 0 ? Math.Min(duty, (byte)Math.Clamp(cap, 1, 100)) : duty;

    private async Task LoopAsync(CancellationToken token)
    {
        byte lastCpu = 0xFF, lastGpu = 0xFF;
        var ticks = 0;
        int lastTarget = -1;
        int dutyC = -1;                             // -1 = 本轮尚未初始化（双风扇共用）
        int validC = 0, validG = 0;                 // 上一个可信转速样本（供 Sanitize）
        int lastActualC = 0, lastActualG = 0;       // 供日志观察收敛情况
        while (!token.IsCancellationRequested)
        {
            ticks++;
            try
            {
                double cpuTemp = _mifs.GetCpuTemperature();
                uint gpuTemp = _gpuTempProvider();

                byte cpuDuty, gpuDuty;
                if (FixedRpmActive)
                {
                    // 固定转速闭环：EC 占空比读数是坏的，反馈用 MIFS fn13 实测转速。
                    // 双风扇共用一个 duty：0xC83C/0xC83D 与物理风扇的对应关系在本机
                    // 与寄存器命名不一致（实测 duty 低的那路反而转得快），分别闭环会
                    // 形成正反馈直接发散（84/20 → 2542/6213）。同型风扇同 duty 的
                    // 转速差 <1%（实测 3008/2998），单 duty 足够精确。
                    int target = _state.FanMaxRpm;
                    // 只有首次进入或目标大跳变才重置到估算初值；±100 的微调保持当前 duty，
                    // 否则每按一次 + 号都会把占空比弹回估算值、风扇猛跳。
                    bool seed = dutyC < 0 || Math.Abs(target - lastTarget) > 800;
                    if (seed)
                    {
                        dutyC = SeedDuty(target);
                        validC = validG = 0;
                    }
                    lastTarget = target;

                    try
                    {
                        var (rC, rG) = _mifs.GetFanSpeeds();
                        int aC = Sanitize(rC, ref validC);
                        int aG = Sanitize(rG, ref validG);
                        // 取平均而非取高：取高会让偏快的那只长期压着另一只
                        int actual = aC > 0 && aG > 0 ? (aC + aG) / 2 : Math.Max(aC, aG);
                        if (actual > 0)
                        {
                            dutyC = StepDuty(dutyC, target, actual);
                            lastActualC = aC;
                            lastActualG = aG;
                        }
                    }
                    catch { }

                    // 官方自定义页的「风扇转速」上限（FanSwitchSpeed）同样约束固定转速，
                    // 把内部积分量一起钳住，否则上限生效时内部会一路加到底、解除后猛冲。
                    if (_state.FanSwitchSpeedEnabled && _state.FanSwitchSpeed is > 0 and < 100)
                        dutyC = Math.Min(dutyC, _state.FanSwitchSpeed);
                    cpuDuty = gpuDuty = (byte)dutyC;
                }
                else if (_state.FanControlRespective && _ec.FanEcSafe)
                {
                    cpuDuty = (byte)Math.Clamp(_state.CpuCurve.DutyForTemp(cpuTemp), 0, 100);
                    var gpuCurve = _state.GpuCurve;
                    gpuDuty = (byte)Math.Clamp(gpuCurve.DutyForTemp(gpuTemp), 0, 100);
                }
                else
                {
                    double effective = Math.Max(cpuTemp, gpuTemp);
                    cpuDuty = gpuDuty = (byte)Math.Clamp(_state.CpuCurve.DutyForTemp(effective), 0, 100);
                }

                // 官方自定义页的「风扇转速」上限（FanSwitchSpeed）。本机 fn20/21 无效，
                // 这里作为 EC 占空比上限落地：只限高不限低，0 视为未设置（防止误停转）。
                cpuDuty = ApplyDutyCap(cpuDuty, _state.FanSwitchSpeedEnabled, _state.FanSwitchSpeed);
                gpuDuty = ApplyDutyCap(gpuDuty, _state.FanSwitchSpeedEnabled, _state.FanSwitchSpeed);

                if (cpuDuty != lastCpu || gpuDuty != lastGpu)
                {
                    if (_ec.FanEcSafe)
                    {
                        // EC 直写占空比 + 手动位 —— 本机实测有效。
                        // SetFanDuty 内部含旧程序 Fan_Speed 同款 RMW 手动位序列。
                        _ec.SetFanDuty(cpuDuty, gpuDuty);
                    }
                    else
                    {
                        // 无 EC 时的回退：固件自定义转速通道
                        try
                        {
                            _mifs.SetFanSpeedSwitch(true);
                            _mifs.SetFanSpeed(cpuDuty);
                        }
                        catch { }
                    }
                    LastCpuDuty = cpuDuty;
                    LastGpuDuty = gpuDuty;
                    lastCpu = cpuDuty;
                    lastGpu = gpuDuty;
                }
                if (ticks % 8 == 1)
                {
                    string capText = _state.FanSwitchSpeedEnabled && _state.FanSwitchSpeed > 0 ? $" cap={_state.FanSwitchSpeed}%" : "";
                    string extra = FixedRpmActive
                        ? $" target={_state.FanMaxRpm} actual={lastActualC}/{lastActualG} err={_state.FanMaxRpm - lastActualC:+0;-0;0}/{_state.FanMaxRpm - lastActualG:+0;-0;0}{capText}"
                        : $" respective={_state.FanControlRespective}{capText}";
                    Log.Info($"fan loop: cpu={cpuTemp:F0}C gpu={gpuTemp}C duty={cpuDuty}/{gpuDuty}{extra}");
                }
            }
            catch
            {
                // 硬件采样偶发失败，下一轮重试
            }
            try { await Task.Delay(2000, token); } catch (TaskCanceledException) { break; }
        }
    }
}
