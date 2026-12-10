using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Ports;
using System.Text;

namespace MaijieController;

/// <summary>
/// 串口中控引擎：连接/握手/监听/存储读写/事件分发。
/// 所有串口访问都在单一后台线程里完成；UI 通过队列提交命令。
/// </summary>
public sealed class ControllerEngine : IDisposable
{
    private readonly LogStore _log;
    private readonly object _cfgLock = new();
    private AppConfig _cfg;
    private readonly ConcurrentQueue<Action> _work = new();

    private CancellationTokenSource? _cts;
    private Thread? _worker;
    private volatile bool _wantConnected;
    private volatile bool _forceReconnect;

    private SerialPort? _port;
    private string? _preferredPort;
    private readonly List<byte> _rx = new();
    private DateTime _lastReadTime = DateTime.MinValue;
    private int _shutdownStarted;
    private ControllerInfoSnapshot? _info;
    private readonly object _infoLock = new();

    public event Action<EngineStatus>? StatusChanged;
    public event Action<ControllerEvent>? EventReceived;
    public event Action<ControllerInfoSnapshot>? InfoChanged;

    public EventPipeline Pipeline { get; }

    public ControllerEngine(AppConfig config, LogStore log)
    {
        _cfg = config.Clone();
        _log = log;
        Pipeline = new EventPipeline(_cfg, log);
        Pipeline.EventReceived += ev => EventReceived?.Invoke(ev);
    }

    public EngineStatus? LastStatus { get; private set; }

    public ControllerInfoSnapshot? Info
    {
        get { lock (_infoLock) return _info; }
    }

    public bool IsConnected => _port?.IsOpen == true;

    private AppConfig Cfg
    {
        get { lock (_cfgLock) return _cfg; }
    }

    // ---------------- 生命周期 ----------------

    public void Start()
    {
        if (_worker != null) return;
        _cts = new CancellationTokenSource();
        _wantConnected = Cfg.AutoConnect;
        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "MaijieSerial" };
        _worker.Start();
        SetStatus(_wantConnected ? EngineState.Connecting : EngineState.Stopped,
            _wantConnected ? "正在连接中控…" : "未连接");
    }

    public void Stop()
    {
        _wantConnected = false;
        try { _cts?.Cancel(); } catch { }
        ClosePort();
        try { _worker?.Join(2500); } catch { }
        _worker = null;
        _cts?.Dispose();
        _cts = null;
        SetStatus(EngineState.Stopped, "已停止");
    }

    public void Connect()
    {
        _wantConnected = true;
        _forceReconnect = true;
        SetStatus(EngineState.Connecting, "正在连接…");
    }

    public void Disconnect()
    {
        _wantConnected = false;
        _forceReconnect = true;
        SetStatus(EngineState.Stopped, "已断开");
    }

    public void UpdateConfig(AppConfig config)
    {
        AppConfig old;
        lock (_cfgLock)
        {
            old = _cfg;
            _cfg = config.Clone();
            Pipeline.UpdateConfig(_cfg);
        }

        if (old.AutoConnect != config.AutoConnect)
        {
            _wantConnected = config.AutoConnect;
        }
        if (!string.Equals(old.Port, config.Port, StringComparison.OrdinalIgnoreCase) ||
            old.BaudRate != config.BaudRate)
        {
            _wantConnected = true;
            _forceReconnect = true;
        }
    }

    public void Dispose() => Stop();

    // ---------------- 后台循环 ----------------

    private void WorkerLoop()
    {
        var ct = _cts!;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_forceReconnect)
                {
                    _forceReconnect = false;
                    ClosePort();
                }

                if (!_wantConnected)
                {
                    ClosePort();
                    Thread.Sleep(200);
                    continue;
                }

                if (_port == null)
                {
                    if (!TryConnect())
                    {
                        SetStatus(EngineState.Reconnecting, "未找到中控，3 秒后重试");
                        Thread.Sleep(3000);
                    }
                    continue;
                }

                if (_work.TryDequeue(out var work))
                {
                    work();
                    continue;
                }

                ReadIntoBuffer(50);
                PumpEvents();
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) break;
                _log.Error("串口循环异常: " + ex.Message);
                ClosePort();
                SetStatus(EngineState.Reconnecting, "连接异常，3 秒后重试");
                Thread.Sleep(3000);
            }
        }
    }

    private bool TryConnect()
    {
        var cfg = Cfg;
        SetStatus(EngineState.Connecting, "正在查找中控…");

        string[] ports;
        if (!string.IsNullOrWhiteSpace(cfg.Port))
        {
            ports = new[] { cfg.Port.Trim() };
        }
        else
        {
            try { ports = SerialPort.GetPortNames().Distinct().ToArray(); }
            catch (Exception ex)
            {
                _log.Error("枚举串口失败: " + ex.Message);
                return false;
            }

            if (_preferredPort is { } preferred && ports.Contains(preferred))
            {
                ports = new[] { preferred }
                    .Concat(ports.Where(p => p != preferred))
                    .ToArray();
            }
        }

        if (ports.Length == 0)
        {
            _log.Warn("没有检测到任何串口");
            SetStatus(EngineState.Reconnecting, "没有可用串口，重试中");
            return false;
        }

        foreach (var name in ports)
        {
            if (!_wantConnected || _cts!.IsCancellationRequested) return false;
            SetStatus(EngineState.Connecting, $"尝试 {name} @ {cfg.BaudRate}…", name, cfg.BaudRate);

            SerialPort? sp = null;
            try
            {
                sp = new SerialPort(name, cfg.BaudRate, Parity.None, 8, StopBits.One)
                {
                    ReadTimeout = 100,
                    WriteTimeout = 1000,
                    DtrEnable = false,
                    RtsEnable = false
                };
                sp.Open();

                if (!Handshake(sp))
                {
                    try { sp.Close(); sp.Dispose(); } catch { }
                    continue;
                }

                _port = sp;
                _preferredPort = name;
                _rx.Clear();
                SetStatus(EngineState.Connected, $"{name} @ {cfg.BaudRate}", name, cfg.BaudRate);
                _log.Info($"中控已连接: {name} @ {cfg.BaudRate}");

                try
                {
                    ReadAllInfoCore();
                }
                catch (Exception ex)
                {
                    _log.Warn("读取中控信息失败: " + ex.Message);
                }
                return true;
            }
            catch (Exception ex)
            {
                _log.Debug($"{name}: {ex.Message}");
                try { sp?.Close(); sp?.Dispose(); } catch { }
            }
        }

        _log.Warn("没有串口响应握手（检查占用/波特率/驱动）");
        SetStatus(EngineState.Reconnecting, "没有串口响应握手，重试中");
        return false;
    }

    private bool Handshake(SerialPort sp)
    {
        _log.Info($"握手 {sp.PortName} @ {sp.BaudRate}…");
        sp.Write(MjProtocol.Handshake, 0, MjProtocol.Handshake.Length);

        var head = ReadExact(sp, 5, 1200);
        if (head is null)
        {
            _log.Debug($"{sp.PortName}: 握手无应答");
            return false;
        }

        var text = Encoding.ASCII.GetString(head);
        if (text != "07 ok" && text != "error")
        {
            _log.Debug($"{sp.PortName}: 握手应答异常 {MjProtocol.ToHex(head)}");
            return false;
        }

        var extra = Drain(sp, 300);
        if (extra.Length > 0)
        {
            _log.Debug($"握手附加字节: {MjProtocol.ToHex(extra)}");
            TryHandleShakeCard(extra);
        }
        _log.Info($"握手成功: {sp.PortName}");
        return true;
    }

    private byte[]? ReadExact(SerialPort sp, int count, int timeoutMs)
    {
        var result = new List<byte>(count);
        var deadline = DateTime.Now.AddMilliseconds(timeoutMs);
        while (result.Count < count && DateTime.Now < deadline)
        {
            try
            {
                int avail = sp.BytesToRead;
                if (avail <= 0)
                {
                    Thread.Sleep(20);
                    continue;
                }
                var buf = new byte[Math.Min(avail, count - result.Count)];
                int n = sp.Read(buf, 0, buf.Length);
                if (n > 0) result.AddRange(buf.AsSpan(0, n).ToArray());
            }
            catch (TimeoutException)
            {
                // ReadTimeout 很短，继续等
            }
        }
        return result.Count >= count ? result.ToArray() : null;
    }

    private byte[] Drain(SerialPort sp, int maxMs)
    {
        var result = new List<byte>();
        var deadline = DateTime.Now.AddMilliseconds(maxMs);
        var lastData = DateTime.Now;
        while (DateTime.Now < deadline)
        {
            try
            {
                int avail = sp.BytesToRead;
                if (avail > 0)
                {
                    var buf = new byte[avail];
                    int n = sp.Read(buf, 0, avail);
                    if (n > 0)
                    {
                        result.AddRange(buf.AsSpan(0, n).ToArray());
                        lastData = DateTime.Now;
                    }
                }
                else if ((DateTime.Now - lastData).TotalMilliseconds > 200)
                {
                    break;
                }
                else
                {
                    Thread.Sleep(20);
                }
            }
            catch (TimeoutException)
            {
                if ((DateTime.Now - lastData).TotalMilliseconds > 200) break;
            }
        }
        return result.ToArray();
    }

    private void TryHandleShakeCard(byte[] extra)
    {
        if (extra.Length <= 6 || extra[0] != 0xAA || extra[1] != 4) return;
        int len = extra[5];
        if (len <= 0 || extra.Length < 6 + len) return;
        var card = MjProtocol.ToHex(extra.AsSpan(6, len));
        Pipeline.Handle(new ControllerEvent(ControllerEventKind.Card,
            $"握手刷卡 卡号={card}", DateTime.Now, new CardPayload(4, card), extra));
    }

    private void ClosePort()
    {
        var sp = _port;
        _port = null;
        try { sp?.Close(); } catch { }
        try { sp?.Dispose(); } catch { }
        _rx.Clear();
    }

    private void SetStatus(EngineState state, string detail, string? port = null, int baud = 115200)
    {
        LastStatus = new EngineStatus(state, detail, port, baud);
        try { StatusChanged?.Invoke(LastStatus); } catch { }
        Pipeline.HandleStatus(LastStatus);
    }

    // ---------------- 收数据 / 事件 ----------------

    private void ReadIntoBuffer(int idleMs)
    {
        var sp = _port;
        if (sp == null) return;
        int avail = sp.BytesToRead;
        if (avail <= 0)
        {
            Thread.Sleep(idleMs);
            return;
        }

        var buf = new byte[avail];
        int n = sp.Read(buf, 0, avail);
        if (n <= 0) return;
        _rx.AddRange(buf.AsSpan(0, n).ToArray());
        if (_rx.Count > 256 * 1024)
        {
            _rx.RemoveRange(0, _rx.Count - 8192);
        }
    }

    private void PumpEvents()
    {
        while (EventParser.TryParse(_rx, out var ev, out int consume) && ev != null)
        {
            if (consume <= 0) break;
            _rx.RemoveRange(0, Math.Min(consume, _rx.Count));
            Pipeline.Handle(ev);
        }

        if (_rx.Count > 4096)
        {
            _rx.RemoveRange(0, _rx.Count - 1024);
        }
    }

    /// <summary>关机计时全部交给 Windows（shutdown /s /t）。</summary>
    public void RequestShutdown(int seconds = 5) => StartShutdown(seconds);

    public void AbortShutdown()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "-a",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            _log.Info("已取消 Windows 关机倒计时");
        }
        catch (Exception ex)
        {
            _log.Error("取消关机失败: " + ex.Message);
        }
        Interlocked.Exchange(ref _shutdownStarted, 0);
    }

    private const string ShutdownComment = "中控请求关机";

    private void StartShutdown(int seconds)
    {
        if (Interlocked.Exchange(ref _shutdownStarted, 1) == 1)
        {
            _log.Debug("已有 Windows 关机倒计时，忽略重复请求");
            return;
        }
        if (seconds < 0) seconds = 0;
        _log.Warn($"执行关机: shutdown.exe -s -f -t {seconds} -c \"{ShutdownComment}\"");
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = $"-s -f -t {seconds} -c \"{ShutdownComment}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception ex)
        {
            _log.Error("执行 shutdown 失败: " + ex.Message);
            Interlocked.Exchange(ref _shutdownStarted, 0);
        }
    }

    // ---------------- 命令队列 ----------------

    private Task<T> Enqueue<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Enqueue(() =>
        {
            try
            {
                if (_port == null) throw new InvalidOperationException("串口未连接");
                tcs.TrySetResult(work());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    public Task<bool> SendRawAsync(byte[] frame) => Enqueue(() =>
    {
        if (frame.Length == 0) throw new ArgumentException("帧为空");
        Send(frame);
        return true;
    });

    public Task<bool> PowerAsync(bool on) => Enqueue(() => PowerCore(on));

    public Task<List<string>?> ReadCardsAsync() => Enqueue(() => ReadCardsCore());

    public Task<bool> WriteCardsAsync(string version, IReadOnlyList<string> cards,
        IProgress<(string Message, double Progress)>? progress = null)
        => Enqueue(() => WriteCardsCore(version, cards, progress));

    public Task<bool> WriteServerAsync(string server) => Enqueue(() => WriteServerCore(server));

    public Task<bool> WriteNewControlCodesAsync(NewControlCodeWrite cfg) => Enqueue(() =>
    {
        var codeFrame = MjProtocol.BuildNewControlCodeFrame(cfg);
        bool ok = WriteRegions(new byte[] { 3, 0xC0, 0 }, 1, codeFrame) &&
                  WriteRegions(new byte[] { 3, 0xC4, 0 }, 1, MjProtocol.BuildMappingFrame(cfg.Mapping));
        return ok;
    });

    public Task<bool> WriteOldControlCodesAsync(OldControlCodeWrite cfg) => Enqueue(() =>
    {
        bool ok = WriteRegions(new byte[] { 3, 0x74, 0 }, 5, MjProtocol.BuildOldControlCodeFrame(cfg));
        return ok;
    });

    public Task<bool> WriteRecordCodesAsync(RecordControlCodeWrite cfg) => Enqueue(() =>
    {
        bool ok = WriteRegions(new byte[] { 3, 0xD0, 0 }, 1, MjProtocol.BuildRecordControlCodeFrame(cfg));
        return ok;
    });

    public Task<ControlCodeInfo?> ReadControlCodesAsync() => Enqueue(() =>
    {
        var frame = ReadRegions(new byte[] { 3, 0xC0, 0 }, 5, retries: 2, timeoutMs: 3000);
        var control = frame is null ? null : MjProtocol.ParseControlCodes(frame);
        if (control is not null)
        {
            var prev = Info ?? new ControllerInfoSnapshot("", null, Cfg.BaudRate, 0, null, null, 0, "", null, null);
            var updated = prev with
            {
                IsOld = control.IsOld,
                Baud = control.Baud,
                Parity = control.Parity,
                ControlCodes = control
            };
            lock (_infoLock) _info = updated;
            try { InfoChanged?.Invoke(updated); } catch { }
        }
        return control;
    });

    public Task<RecordCodeInfo?> ReadRecordCodesAsync() => Enqueue(() =>
    {
        var frame = ReadRegions(new byte[] { 3, 0xD0, 0 }, 1, retries: 2, timeoutMs: 2000);
        return frame is null ? null : MjProtocol.ParseRecordCodes(frame);
    });

    public Task<string?> ReadRawAsync(byte[] address, byte regions) => Enqueue(() =>
    {
        var frame = ReadRegions(address, regions, retries: 3, timeoutMs: 3000);
        return frame is null ? null : MjProtocol.ToHex(frame);
    });

    public Task<bool> WriteRawAsync(byte[] address, byte regions, byte[] content) =>
        Enqueue(() =>
        {
            bool ok = WriteRegions(address, regions, content);
            return ok;
        });

    public Task<string?> ReadServerAsync() => Enqueue(() =>
    {
        var frame = ReadRegions(new byte[] { 3, 0xDA, 0 }, 2, retries: 2, timeoutMs: 2000);
        return frame is null ? null : MjProtocol.ParseServer(frame);
    });

    public Task<string?> ReadMacAsync() => Enqueue(() =>
    {
        var mac = ReadMacCore();
        return mac;
    });

    public Task<CardRecordInfo?> ReadCardInfoAsync() => Enqueue(() =>
    {
        var frame = ReadRegions(new byte[] { 2, 0x02, 0 }, 1, retries: 3, timeoutMs: 5000);
        return frame is null ? null : MjProtocol.ParseCardInfo(frame);
    });

    // ---------------- 串口事务 ----------------

    private void Send(byte[] data)
    {
        var sp = _port ?? throw new InvalidOperationException("串口未连接");
        sp.Write(data, 0, data.Length);
    }

    private byte[]? ReadRegions(byte[] address, byte regions, int retries = 5, int timeoutMs = 5000)
    {
        PumpEvents();
        var cfg = Cfg;
        var since = DateTime.Now - _lastReadTime;
        if (since >= TimeSpan.Zero && since.TotalMilliseconds < 1000)
        {
            Thread.Sleep(1000 - (int)since.TotalMilliseconds);
        }
        _lastReadTime = DateTime.Now;

        var request = MjProtocol.BuildRead(address, regions);
        for (int attempt = 1; attempt <= retries; attempt++)
        {
            if (_port == null) throw new InvalidOperationException("串口未连接");

            // 丢掉上一轮的残包，但先处理已经完整的事件
            PumpEvents();
            _rx.Clear();
            Send(request);

            var response = WaitStorage(address, regions, timeoutMs);
            if (response != null) return response;

            _log.Warn($"读取 {MjProtocol.ToHex(address)} 第 {attempt}/{retries} 次失败");
            Thread.Sleep(150);
        }
        return null;
    }

    private byte[]? WaitStorage(byte[] address, byte regions, int timeoutMs)
    {
        int expected = 7 + 512 * regions + 2;
        int expectedNon521 = expected + 2;
        var deadline = DateTime.Now.AddMilliseconds(timeoutMs);

        while (DateTime.Now < deadline)
        {
            ReadIntoBuffer(100);

            int idx = FindStorageHeader(address, regions);
            if (idx >= 0)
            {
                if (_rx.Count >= idx + expected)
                {
                    var candidate = _rx.GetRange(idx, expected).ToArray();
                    if (MjProtocol.CheckFrame521(candidate))
                    {
                        _rx.RemoveRange(idx, expected);
                        return candidate;
                    }
                }

                if (_rx.Count >= idx + expectedNon521)
                {
                    var candidate = _rx.GetRange(idx, expectedNon521).ToArray();
                    if (MjProtocol.CheckFrameNon521(candidate))
                    {
                        _rx.RemoveRange(idx, expectedNon521);
                        return candidate;
                    }

                    _log.Warn("存储应答校验失败，丢弃一帧");
                    _rx.RemoveRange(idx, expectedNon521);
                    return null;
                }
            }
        }
        return null;
    }

    private int FindStorageHeader(byte[] address, byte regions)
    {
        for (int i = 0; i + 7 <= _rx.Count; i++)
        {
            if (_rx[i] == 0xAA && _rx[i + 1] == 0x23 &&
                _rx[i + 2] == address[0] && _rx[i + 3] == address[1] && _rx[i + 4] == address[2] &&
                _rx[i + 5] == regions && _rx[i + 6] == regions)
            {
                return i;
            }
        }
        return -1;
    }

    private bool WriteRegions(byte[] address, byte regions, byte[] content, int retries = 5)
    {
        var frame = MjProtocol.BuildWrite(address, regions, content);
        for (int attempt = 1; attempt <= retries; attempt++)
        {
            if (_port == null) throw new InvalidOperationException("串口未连接");
            PumpEvents();
            _rx.Clear();
            Send(frame);

            if (WaitForAck(5000)) return true;
            _log.Warn($"写入 {MjProtocol.ToHex(address)} 第 {attempt}/{retries} 次失败");
            Thread.Sleep(150);
        }
        return false;
    }

    private bool WaitForAck(int timeoutMs)
    {
        var deadline = DateTime.Now.AddMilliseconds(timeoutMs);
        while (DateTime.Now < deadline)
        {
            ReadIntoBuffer(100);
            for (int i = 0; i + MjProtocol.WriteAck.Length <= _rx.Count; i++)
            {
                bool ok = true;
                for (int j = 0; j < MjProtocol.WriteAck.Length; j++)
                {
                    if (_rx[i + j] != MjProtocol.WriteAck[j]) { ok = false; break; }
                }
                if (ok)
                {
                    _rx.RemoveRange(i, MjProtocol.WriteAck.Length);
                    return true;
                }
            }
        }
        return false;
    }

    private string? ReadMacCore()
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            if (_port == null) throw new InvalidOperationException("串口未连接");
            PumpEvents();
            _rx.Clear();
            Send(MjProtocol.MacRequest);

            var deadline = DateTime.Now.AddMilliseconds(3000);
            while (DateTime.Now < deadline)
            {
                ReadIntoBuffer(100);
                for (int i = 0; i + 26 <= _rx.Count; i++)
                {
                    bool head = true;
                    for (int j = 0; j < MjProtocol.MacHeader.Length; j++)
                    {
                        if (_rx[i + j] != MjProtocol.MacHeader[j]) { head = false; break; }
                    }
                    if (!head) continue;
                    if (_rx[i + 8] != (byte)':' || _rx[i + 11] != (byte)':' ||
                        _rx[i + 14] != (byte)':' || _rx[i + 17] != (byte)':' ||
                        _rx[i + 20] != (byte)':')
                    {
                        continue;
                    }

                    var frame = _rx.GetRange(i, 26).ToArray();
                    _rx.RemoveRange(i, 26);
                    return MjProtocol.ParseMac(frame);
                }
            }
            _log.Warn($"读取 MAC 第 {attempt}/3 次失败");
        }
        return null;
    }

    private bool PowerCore(bool on)
    {
        var frame = MjProtocol.BuildPower(on);
        _log.Info($"发送中控{(on ? "开机" : "关机")}命令（4 次）");
        for (int i = 0; i < 4; i++)
        {
            Send(frame);
            Thread.Sleep(500);
        }
        return true;
    }

    // ---------------- 信息 / 卡号 ----------------

    private ControllerInfoSnapshot ReadAllInfoCore()
    {
        _log.Info("开始读取基础信息…");

        var prev = Info;
        var version = prev?.Version ?? "";
        bool? isOld = prev?.IsOld;
        string? server = prev?.Server;
        string? mac = prev?.Mac;

        // 基础信息只读版本；旧版已经确认过就不再等 03C800 超时
        if (prev?.IsOld != true)
        {
            var versionFrame = ReadRegions(new byte[] { 3, 0xC8, 0 }, 1, retries: 1, timeoutMs: 1200);
            if (versionFrame != null) version = MjProtocol.ParseVersion(versionFrame);

            if (prev?.IsOld is null)
            {
                isOld = string.IsNullOrWhiteSpace(version) ? true : false;
            }
        }

        // 新版才读服务器/MAC；旧版跳过，卡号和控制码交给各自页面按需读取
        if (isOld != true)
        {
            var serverFrame = ReadRegions(new byte[] { 3, 0xDA, 0 }, 2, retries: 1, timeoutMs: 2000);
            if (serverFrame != null) server = MjProtocol.ParseServer(serverFrame);
            mac = ReadMacCore() ?? mac;
        }

        var snapshot = new ControllerInfoSnapshot(
            version,
            isOld,
            prev?.Baud ?? Cfg.BaudRate,
            prev?.Parity ?? 0,
            server,
            mac,
            prev?.CardCount ?? 0,
            prev?.CardVersion ?? "",
            prev?.ControlCodes,
            prev?.RecordCodes);

        lock (_infoLock) _info = snapshot;
        try { InfoChanged?.Invoke(snapshot); } catch { }

        _log.Info($"基础信息: 版本={(string.IsNullOrWhiteSpace(version) ? "无" : version)}, " +
                  $"{snapshot.IsOldText}, MAC={(mac ?? "无")}");
        return snapshot;
    }

    private List<string>? ReadCardsCore()
    {
        _log.Info("开始读取卡号…");
        var frame = ReadRegions(new byte[] { 2, 0x04, 0 }, 60, retries: 3);
        if (frame == null)
        {
            _log.Error("读取卡号失败");
            return null;
        }

        var cards = MjProtocol.ParseCards(frame);
        _log.Info($"读取到 {cards.Count} 张卡");
        return cards;
    }

    private bool WriteCardsCore(string version, IReadOnlyList<string> cards,
        IProgress<(string Message, double Progress)>? progress)
    {
        if (cards.Count > 3840) throw new InvalidOperationException("卡号数量超过 3840 张");

        _log.Info($"开始写入 {cards.Count} 张卡，版本 {version}…");
        var content = MjProtocol.BuildCardContents(cards);
        int chunkCount = (int)Math.Ceiling(content.Length / 10240.0);
        int addrByte = 2;

        for (int i = 0; i < chunkCount; i++)
        {
            int offset = i * 10240;
            int len = Math.Min(10240, content.Length - offset);
            var list = new List<byte>(content.AsSpan(offset, len).ToArray());

            int regions = (int)Math.Ceiling(list.Count / 512.0);
            if (i == 0)
            {
                regions++;
                var header = MjProtocol.BuildCardInfo((short)cards.Count, regions, version);
                list.InsertRange(0, header);
            }

            int total = regions * 512;
            if (list.Count < total) list.AddRange(new byte[total - list.Count]);
            if (regions > 255) throw new InvalidOperationException("写入区数超过 255");

            if (!WriteRegions(new byte[] { 2, (byte)addrByte, 0 }, (byte)regions, list.ToArray()))
            {
                _log.Error($"写入卡号第 {i + 1}/{chunkCount} 块失败");
                return false;
            }

            _log.Info($"写入卡号 {i + 1}/{chunkCount} 块完成");
            progress?.Report(("写入卡号", (i + 1.0) / chunkCount));

            if (i == 0) addrByte += 2;
            addrByte += 40;
        }

        if (Info != null)
        {
            var updated = Info with { CardCount = (short)cards.Count, CardVersion = version };
            lock (_infoLock) _info = updated;
            try { InfoChanged?.Invoke(updated); } catch { }
        }
        _log.Info("卡号写入完成");
        return true;
    }

    private bool WriteServerCore(string server)
    {
        var bytes = Encoding.ASCII.GetBytes(server);
        if (bytes.Length > 1024) throw new InvalidOperationException("服务器地址过长（最多 1024 字节）");
        var data = new byte[1024];
        Array.Copy(bytes, data, bytes.Length);
        var ok = WriteRegions(new byte[] { 3, 0xDA, 0 }, 2, data);
        _log.Info(ok ? "中控服务器地址已写入" : "中控服务器地址写入失败");
        return ok;
    }
}
