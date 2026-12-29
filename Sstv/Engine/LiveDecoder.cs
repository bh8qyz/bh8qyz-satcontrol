using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace SatControl.Sstv
{
    /// <summary>
    /// 实时解码：边收音频边解调，VIS 一到就开帧，按行往上贴，整帧收完自动存 PNG。
    /// 内部把音频切成 0.5s 的小块增量做希尔伯特解调，避免每次重算整段。
    /// </summary>
    internal sealed class LiveDecoder : IDisposable
    {
        /// <summary>解出一帧（或进度）时回调：图像、状态文字、是否整帧完成、存盘路径。</summary>
        public event Action<Bitmap, string, bool, string> FrameReady;
        public event Action<string> Status;
        /// <summary>调试用：仅在挂接了处理函数时按 0.5s 节流输出内部状态。</summary>
        public event Action<string> Diag;
        private DateTime _lastDiag = DateTime.MinValue;

        private void D(string s)
        {
            if (Diag == null) return;
            if ((DateTime.UtcNow - _lastDiag).TotalMilliseconds < 500) return;
            _lastDiag = DateTime.UtcNow;
            Diag(s);
        }

        private const int STATE_SEARCH = 0, STATE_WAIT_SYNC = 1, STATE_DECODE = 2;

        private readonly int _fs;
        private readonly SstvMode _forced;
        private readonly bool _autoLevel;
        private readonly string _saveDir;
        private readonly RawRecorder _rec;

        private readonly object _lock = new object();
        private readonly Queue<float[]> _incoming = new Queue<float[]>();
        private readonly List<float> _raw = new List<float>();
        private long _rawBase;
        private readonly List<float> _freq = new List<float>();
        private long _freqBase;
        private long _demodCursor;
        private double _searchPos;
        private DateTime _lastSearchCheck = DateTime.MinValue;
        private DateTime _lastData = DateTime.UtcNow;

        private int _state = STATE_SEARCH;
        private SstvMode _mode;
        private int _W, _H;
        private float[][] _planes;
        private bool[] _isCb, _found, _bad;
        private double[] _grid;
        private int _rowCursor;        private int _lastEmitRow;
        private double _lineSec;
        private double _visEnd = -1;
        private float[] _scratch;
        private long _frameRawStart = -1;    // 整帧起点(原始样本号)，整帧收完用它做一次整体精解

        private Thread _thread;
        private volatile bool _running;

        public string LastSavedPath { get; private set; }

        public LiveDecoder(int fs, SstvMode forced, bool autoLevel, string saveDir)
        {
            _fs = fs;
            _forced = forced;
            _autoLevel = autoLevel;
            _saveDir = saveDir;
            _scratch = new float[Math.Max(64, fs / 50)];
            if (!string.IsNullOrEmpty(saveDir))
            {
                Directory.CreateDirectory(saveDir);
                try { _rec = new RawRecorder(saveDir, fs); } catch { _rec = null; }
            }
        }

        /// <summary>本次实时接收顺手录下的原始音频（16bit WAV），没有则返回 null。</summary>
        public string RecordingPath { get { return _rec?.Path; } }

        /// <summary>已录样本数（调试用）。</summary>
        public long RecordedSamples { get { return _rec?.Samples ?? -1; } }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "SSTV-Live" };
            _thread.Start();
        }

        public void Push(float[] mono)
        {
            if (mono == null || mono.Length == 0) return;
            lock (_lock) _incoming.Enqueue(mono);
            _lastData = DateTime.UtcNow;
        }

        private void Loop()
        {
            while (_running)
            {
                bool did = false;
                while (true)
                {
                    float[] block = null;
                    lock (_lock)
                    {
                        if (_incoming.Count > 0) block = _incoming.Dequeue();
                    }
                    if (block == null) break;
                    _raw.AddRange(block);
                    try { _rec?.Write(block); } catch { }
                    did = true;
                }

                if (did)
                {
                    try
                    {
                        DemodulateNew();
                        Step();
                        Trim();
                    }
                    catch (Exception ex)
                    {
                        Status?.Invoke("实时解码出错：" + ex.Message);
                    }
                }
                Thread.Sleep(did ? 10 : 40);
            }
        }

        // ---------- 增量解调 ----------

        private void DemodulateNew()
        {
            int chunk = _fs / 2;            // 每次 0.5s
            int pad = _fs / 20;             // 前后各 50ms 保护带，避开希尔伯特端点效应
            long avail = _rawBase + _raw.Count;

            while (_demodCursor + chunk <= avail)
            {
                long start = Math.Max(_rawBase, _demodCursor - pad);
                long end = Math.Min(avail, _demodCursor + chunk + pad);
                int len = (int)(end - start);
                if (len < 32) break;

                var slice = new float[len];
                _raw.CopyTo((int)(start - _rawBase), slice, 0, len);
                var f = FmDemod.Demodulate(slice, _fs);

                int from = (int)(_demodCursor - start);
                int to = (int)(_demodCursor + chunk - start);
                for (int i = from; i < to && i < f.Length; i++) _freq.Add(f[i]);
                _demodCursor += chunk;
            }
        }

        private double AvailSec
        {
            get
            {
                long end = _freqBase + _freq.Count;
                return end > 0 ? (double)end / _fs : 0;
            }
        }

        /// <summary>取 [from,to) 秒的频率轨迹，同时给出实际起点（被裁剪时可能晚于 from）。</summary>
        private float[] Slice(double from, double to, out double actualStart)
        {
            long a = Math.Max(_freqBase, (long)(from * _fs));
            long b = Math.Min(_freqBase + _freq.Count, (long)(to * _fs));
            actualStart = (double)a / _fs;
            if (b <= a) return Array.Empty<float>();
            var arr = new float[b - a];
            _freq.CopyTo((int)(a - _freqBase), arr, 0, arr.Length);
            return arr;
        }

        // ---------- 状态机 ----------

        private void Step()
        {
            double avail = AvailSec;
            if (avail <= 0) return;

            if (_state == STATE_SEARCH)
            {
                if (avail < _searchPos + 2.8) return;
                // VIS 试解很费，250ms 检查一次就够
                if ((DateTime.UtcNow - _lastSearchCheck).TotalMilliseconds < 250) return;
                _lastSearchCheck = DateTime.UtcNow;

                double s0 = Math.Max(0, _searchPos - 0.45);
                var slice = Slice(s0, _searchPos + 3.0, out double s0Real);
                if (slice.Length > _fs)
                {
                    var vis = VisDetector.Detect(slice, _fs);
                    if (vis.Found && vis.Code >= 0)
                    {
                        var m = _forced ?? SstvModes.ByVis(vis.Code);
                        if (m != null)
                        {
                            BeginFrame(m, s0Real + vis.ImageStart);
                            Status?.Invoke($"VIS 识别：{m.Name}，开始接收");
                            return;
                        }
                    }

                    // 没有 VIS 时，看同步脉冲周期是否稳定，稳的话直接按该模式开解
                    var runs = SyncOf(slice);
                    if (runs.Count >= 10)
                    {
                        var deltas = new List<double>();
                        for (int i = 1; i < runs.Count; i++)
                        {
                            double d = runs[i].Start - runs[i - 1].Start;
                            if (d > 0.03 && d < 3.0) deltas.Add(d * 1000);
                        }
                        if (deltas.Count >= 8)
                        {
                            deltas.Sort();
                            double med = deltas[deltas.Count / 2];
                            foreach (var m in SstvModes.All)
                            {
                                if (Math.Abs(med - m.LineMs) > 3.0) continue;
                                BeginFrame(m, -1);
                                _grid[0] = PickStableRun(runs, s0Real, m.LineMs);
                                _frameRawStart = Math.Max(0, (long)((_grid[0] - 0.25) * _fs));
                                _rowCursor = 0;
                                _lastEmitRow = 0;
                                Status?.Invoke($"无 VIS，按行周期 {med:F0}ms 判定为 {m.Name}");
                                return;
                            }
                        }
                    }
                }

                _searchPos += 2.4;
                Status?.Invoke("等待 SSTV 信号…");
            }
            else if (_state == STATE_WAIT_SYNC)
            {
                double from = _visEnd - 0.02;
                double to = Math.Min(avail, _visEnd + 2.5);
                if (to <= from) return;
                var slice = Slice(from, to, out double start);
                var runs = SyncOf(slice);
                if (runs.Count > 0)
                {
                    // VIS 头后面常混着几个假的 1200Hz 短脉冲，不能直接拿第一个当首行：
                    // 要挑“后面连续几行周期都对得上”的那个。
                    double anchor = PickStableRun(runs, start, _mode.LineMs);
                    _grid[0] = anchor;
                    _frameRawStart = Math.Max(0, (long)((anchor - 0.25) * _fs));
                    _rowCursor = 0;
                    _lastEmitRow = 0;
                    _state = STATE_DECODE;
                    return;
                }
                if (avail > _visEnd + 3.0)
                {
                    Status?.Invoke("没等到行同步，回到搜索");
                    _state = STATE_SEARCH;
                    _searchPos = _visEnd + 0.5;
                }
            }
            else
            {
                DecodeAvailable(avail);
            }
        }

        /// <summary>
        /// 在一段解调数据里找同步脉冲：先用抗噪的滑窗判定（真实电波 + 噪声下单点判定基本失效），
        /// 找得太少时再退回老的单点判定。
        /// </summary>
        private List<SstvDecoderEngine.SyncRun> SyncOf(float[] slice)
        {
            var r = SstvDecoderEngine.FindSyncRunsRobust(slice, _fs, 1200f, 0, slice.Length / (double)_fs);
            if (r.Count < 2) r = SstvDecoderEngine.FindSyncRuns(slice, _fs, 1200, 100, 0.003);
            return r;
        }

        /// <summary>从候选同步脉冲里挑第一个“后面连续 5 行周期都对得上”的，作为首行起点（秒）。</summary>
        private static double PickStableRun(List<SstvDecoderEngine.SyncRun> runs, double sliceStart, double lineMs)
        {
            for (int i = 0; i < runs.Count; i++)
            {
                int ok = 0;
                for (int k = 1; k <= 5 && i + k < runs.Count; k++)
                {
                    double d = (runs[i + k].Start - runs[i].Start) * 1000.0;
                    if (Math.Abs(d - k * lineMs) < 4.0) ok++;
                    else break;
                }
                if (ok >= 4) return sliceStart + runs[i].Start;
            }
            return sliceStart + runs[0].Start;
        }

        private void BeginFrame(SstvMode m, double visImageStart)
        {
            _mode = m;
            _W = m.Width;
            _H = m.Height;
            _planes = new float[7][];
            for (int i = 0; i < 7; i++) _planes[i] = new float[_H * _W];
            for (int i = 0; i < _H * _W; i++) { _planes[3][i] = 128f; _planes[4][i] = 128f; }
            _grid = new double[_H];
            _isCb = new bool[_H];
            _found = new bool[_H];
            _bad = new bool[_H];
            _rowCursor = 0;
            _lastEmitRow = 0;
            _lineSec = 0;                     // 首行解码时再置为标称行周期
            _visEnd = visImageStart;
            _state = visImageStart >= 0 ? STATE_WAIT_SYNC : STATE_DECODE;
        }

        private void DecodeAvailable(double avail)
        {
            double nominal = _mode.LineMs / 1000.0;
            if (_lineSec <= 0) _lineSec = nominal;

            while (_rowCursor < _H)
            {
                double lineSec = _lineSec;
                double t0 = _grid[_rowCursor];
                // 斜切校正：实测行周期相对于标称的比值，行内各段按时基比例缩放，竖线不再被拉歪
                double rowScale = nominal > 0 ? lineSec / nominal : 1.0;
                if (rowScale < 0.97) rowScale = 0.97;
                if (rowScale > 1.03) rowScale = 1.03;
                D($"row={_rowCursor}/{_H} avail={avail:F3} t0={t0:F3} period={lineSec * 1000:F2}ms scale={rowScale:F4}");
                if (t0 + nominal * rowScale * 1.05 > avail - 0.01) break;

                var f = Slice(t0 - 0.005, t0 + nominal * rowScale * 1.05 + 0.01, out double actual);
                if (f.Length < 32) break;
                SstvDecoderEngine.DecodeRow(f, _fs, t0 - actual, _mode, _planes, _rowCursor, _W, _isCb, _found, _scratch, _bad, rowScale);
                _rowCursor++;

                // 下一行起点：先在预测位置附近找同步；找不到就放宽到半个行周期（丢样/时基漂移的兜底）
                if (_rowCursor < _H)
                {
                    double pred = t0 + lineSec;
                    double next = pred;
                    double found = 1e9;

                    foreach (double half in new[] { 0.010, 0.25 * lineSec })
                    {
                        double w0 = pred - half, w1 = Math.Min(avail, pred + half);
                        if (w1 - w0 < 0.01) break;
                        var w = Slice(w0, w1, out double wStart);
                        var runs = SyncOf(w);
                        foreach (var r in runs)
                        {
                            double t = wStart + r.Start;
                            double d = Math.Abs(t - pred);
                            if (d < found) { found = d; next = t; }
                        }
                        if (found < half * 0.9) break;
                    }
                    if (found > 1e8 || Math.Abs(next - t0 - nominal) > nominal * 0.5)
                        next = t0 + lineSec;

                    // 用实测的相邻行间隔自适应跟踪时基（电台/声卡之间常有千分之几的采样率偏差）
                    double meas = next - t0;
                    if (Math.Abs(meas - nominal) < nominal * 0.06 && meas > nominal * 0.6)
                        _lineSec = _lineSec * 0.85 + meas * 0.15;
                    else
                        _lineSec = _lineSec * 0.98 + nominal * 0.02;

                    _grid[_rowCursor] = next;
                }

                if (_rowCursor - _lastEmitRow >= 8)
                {
                    _lastEmitRow = _rowCursor;
                    Emit(false);
                }
            }

            if (_rowCursor >= _H)
            {
                Emit(true);
                _state = STATE_SEARCH;
                _searchPos = _grid[_H - 1] + _lineSec + 0.4;
                return;
            }

            int idle = (int)(DateTime.UtcNow - _lastData).TotalMilliseconds;
            if (_rowCursor > 6 && idle > 2500)
            {
                Status?.Invoke($"信号中断，已收 {_rowCursor}/{_H} 行");
                Emit(true);
                _state = STATE_SEARCH;
                _searchPos = avail + 0.2;
            }
        }

        private void Emit(bool final)
        {
            if (_planes == null) return;
            try
            {
                var planes = new float[7][];
                for (int i = 0; i < 7; i++)
                {
                    planes[i] = new float[_H * _W];
                    Array.Copy(_planes[i], planes[i], _planes[i].Length);
                }
                if (_mode.Robot36) SstvDecoderEngine.RepairBrokenRows(planes, _bad, _mode, _W, _H, _rowCursor);
                if (_mode.Robot36) SstvDecoderEngine.FillRobot36Chroma(planes, _isCb, _found, _W, _H);
                if (_autoLevel) SstvDecoderEngine.ApplyAutoLevel(planes, _mode, _W, _rowCursor);
                var bmp = SstvDecoderEngine.ComposeBitmap(planes, _mode, _W, _H);

                // 整帧收完再“回头精解”一遍：实时逐行跟踪会有几十毫秒的累积偏差，
                // 用同一起点把整段音频交给整段解码器（逐行重锚 + 坏行修补）出图，画质明显更干净。
                if (final)
                {
                    var refined = RefineFullFrame();
                    if (refined != null) { bmp.Dispose(); bmp = refined; }
                }

                string path = null;
                if (final && !string.IsNullOrEmpty(_saveDir))
                {
                    try
                    {
                        string name = $"live_{DateTime.Now:yyyyMMdd_HHmmss}_{_mode.Name.Replace(' ', '-')}_{_W}x{_H}.png";
                        path = Path.Combine(_saveDir, name);
                        bmp.Save(path, ImageFormat.Png);
                        LastSavedPath = path;
                    }
                    catch { path = null; }
                }

                string msg = final
                    ? $"收到 {_mode.Name} 整帧（{_rowCursor}/{_H} 行）"
                    : $"{_mode.Name} 接收中 {_rowCursor}/{_H} 行";
                FrameReady?.Invoke(bmp, msg, final, path);
            }
            catch (Exception ex)
            {
                Status?.Invoke("出图失败：" + ex.Message);
            }
        }

        /// <summary>把本帧的原始音频写成临时 WAV，交给整段解码器精解一次。失败返回 null。</summary>
        private Bitmap RefineFullFrame()
        {
            try
            {
                if (_frameRawStart < 0) { Status?.Invoke("精解跳过：帧起点未知"); return null; }
                long from = Math.Max(_rawBase, _frameRawStart);
                long to = _rawBase + _raw.Count;
                if (to - from < _fs * 2) { Status?.Invoke($"精解跳过：原始音频不足 {to - from}/{_fs * 2}"); return null; }

                string path = Path.Combine(Path.GetTempPath(), "sstv_live_" + Guid.NewGuid().ToString("N") + ".wav");
                using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                using (var bw = new BinaryWriter(fs))
                {
                    int n = (int)(to - from);
                    bw.Write(new[] { 'R', 'I', 'F', 'F' });
                    bw.Write(36 + n * 2);
                    bw.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
                    bw.Write(16); bw.Write((short)1); bw.Write((short)1);
                    bw.Write(_fs); bw.Write(_fs * 2); bw.Write((short)2); bw.Write((short)16);
                    bw.Write(new[] { 'd', 'a', 't', 'a' });
                    bw.Write(n * 2);
                    for (int i = 0; i < n; i++)
                    {
                        float v = _raw[(int)(from - _rawBase) + i];
                        if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
                        bw.Write((short)Math.Round(v * 32767f));
                    }
                }

                var r = SstvDecoderEngine.Decode(path, _mode, null, default, _autoLevel);
                try { File.Delete(path); } catch { }
                if (r?.Image != null) Status?.Invoke("整帧精解完成");
                return r?.Image;
            }
            catch (Exception ex) { Status?.Invoke("整帧精解失败：" + ex.Message); return null; }
        }

        private void Trim()
        {
            long keepFreq = (long)(240 * _fs);
            if (_freq.Count > keepFreq + _fs)
            {
                int drop = (int)(_freq.Count - keepFreq);
                _freq.RemoveRange(0, drop);
                _freqBase += drop;
            }
            long keepRaw = (long)(60 * _fs);   // 整帧精解要回头取这 36 秒音频，留足 60 秒
            if (_raw.Count > keepRaw + _fs)
            {
                int drop = (int)(_raw.Count - keepRaw);
                _raw.RemoveRange(0, drop);
                _rawBase += drop;
            }
        }

        public void Stop()
        {
            _running = false;
            try { _thread?.Join(1500); } catch { }
            // 停止时若正好在半帧中间，把已收到的部分存下来
            if (_state == STATE_DECODE && _rowCursor > 0 && _planes != null)
            {
                _state = STATE_SEARCH;
                try { Emit(true); } catch { }
            }
        }

        public void Dispose()
        {
            Stop();
            try { _rec?.Dispose(); } catch { }
        }
    }
}


