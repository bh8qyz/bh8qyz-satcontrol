using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SatControl.Video.Auto
{
    /// <summary>
    /// 系统解码实时取帧（不依赖 ffmpeg.exe）：
    /// 取流线程把 AU 封装成 TS，按关键帧切段写进不同的临时文件（写完即关闭、文件互不复用）；
    /// 解码线程按顺序打开这些“已写完”的段文件，让 Windows 自带的 TS 解析 + H.264 解码器出图，
    /// 并按帧节奏发布，做到画面连续、无共享冲突。
    /// </summary>
    internal sealed class TsSegmentDecoder : IDisposable
    {
        private const int MF_SOURCE_READER_FIRST_VIDEO_STREAM = unchecked((int)0xFFFFFFFC);

        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr attributes, out IntPtr reader);

        private readonly string _dir;
        private readonly TsMuxer _muxer = new TsMuxer();
        private readonly object _gate = new object();
        private readonly Queue<SegJob> _ready = new Queue<SegJob>();
        private readonly Thread _worker;
        private volatile bool _stopping;

        private FileStream _curFile;
        private string _curPath;
        private int _segIndex;
        private long _segFirstPts;
        private int _segFrames;
        private long _pts;
        private readonly List<long> _curTimes = new List<long>();   // 该段每帧的到达时刻（TickCount64）

        /// <summary>一段已写完的数据：路径 + 每帧到达时刻，用于按真实时间对齐播放。</summary>
        private sealed class SegJob
        {
            public string Path;
            public long[] Times;
        }

        private readonly object _frameGate = new object();
        private Bitmap _latest;

        public Action<string> Log = delegate { };
        public int Frames;
        public int Segments;
        public int DroppedSegments;    // 追帧丢弃的旧段数（解码跟不上时只保留最新一段）
        public int LastWidth, LastHeight;
        public int LastLagMs;          // 当前播出的这一帧距它到达本机的时间差（端到端延迟）
        public string LastError;

        /// <summary>段最短时长（毫秒）：太短会增加重开次数，太长会增加延迟。</summary>
        public int MinSegmentMs = 700;
        /// <summary>发布节奏（毫秒/帧），0 表示按解出速度直接刷新。</summary>
        public int FrameIntervalMs = 66;
        /// <summary>允许的最大播放延迟（毫秒）：超过就跳掉段开头那几帧，把延迟压回这个值以内。</summary>
        public int TargetLagMs = 7000;
        /// <summary>待解码队列上限：解码跟不上时只留最新的一段，直接丢旧的（追帧，避免越拖越远）。</summary>
        public int MaxQueuedSegments = 1;

        public TsSegmentDecoder(string dir)
        {
            _dir = dir;
            try { Directory.CreateDirectory(dir); } catch { }
            foreach (var f in Directory.GetFiles(dir, "seg_*.ts")) { try { File.Delete(f); } catch { } }
            _worker = new Thread(Worker) { IsBackground = true, Name = "MF-TS-Seg" };
        }

        public void Start() { _worker.Start(); }

        /// <summary>送入一个 AU（Annex-B）。由取流线程调用。</summary>
        public void Feed(byte[] au, bool keyFrame)
        {
            if (au == null || au.Length == 0) return;
            long pts = _pts;
            _pts += 6000;                              // 15fps → 90000/15

            byte[] ts = null;
            SegJob closed = null;
            long now = Environment.TickCount64;
            lock (_gate)
            {
                bool needNew = _curFile == null
                               || (keyFrame && _segFrames > 0 && (pts - _segFirstPts) >= MinSegmentMs * 90);

                if (needNew)
                {
                    // 先关闭当前段（关闭后系统才能安全打开读取）
                    if (_curFile != null)
                    {
                        try { _curFile.Dispose(); } catch { }
                        closed = new SegJob { Path = _curPath, Times = _curTimes.ToArray() };
                        _curFile = null;
                    }
                    _segIndex++;
                    _curPath = Path.Combine(_dir, "seg_" + _segIndex.ToString("D6") + ".ts");
                    _curFile = new FileStream(_curPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                    _segFirstPts = pts;
                    _segFrames = 0;
                    _curTimes.Clear();
                }

                ts = _muxer.WriteAu(au, keyFrame, pts - _segFirstPts);
                try { _curFile.Write(ts, 0, ts.Length); _curFile.Flush(); }
                catch (Exception ex) { LastError = "写段失败 " + ex.Message; }
                _segFrames++;
                _curTimes.Add(now);

                if (closed != null) EnqueueLocked(closed);
            }
        }

        /// <summary>入队并按上限裁掉最旧的段（调用方必须已持有 _gate）。</summary>
        private void EnqueueLocked(SegJob job)
        {
            _ready.Enqueue(job);
            int dropped = 0;
            int cap = MaxQueuedSegments < 1 ? 1 : MaxQueuedSegments;
            while (_ready.Count > cap)
            {
                var old = _ready.Dequeue();
                try { File.Delete(old.Path); } catch { }
                dropped++;
            }
            if (dropped > 0)
            {
                DroppedSegments += dropped;
                Log("解码跟不上，追帧丢弃 " + dropped + " 段（只留最新一段）");
            }
            Monitor.PulseAll(_gate);
        }

        /// <summary>强制收尾当前段（重连、断流后用），避免把新会话的帧接到旧段里。</summary>
        public void ForceNewSegment()
        {
            SegJob closed = null;
            lock (_gate)
            {
                if (_curFile != null)
                {
                    try { _curFile.Dispose(); } catch { }
                    closed = new SegJob { Path = _curPath, Times = _curTimes.ToArray() };
                    _curFile = null;
                    _curPath = null;
                    _segFrames = 0;
                    _curTimes.Clear();
                    if (closed != null) EnqueueLocked(closed);
                }
            }
        }

        public Bitmap TakeLatest()
        {
            lock (_frameGate) { var b = _latest; _latest = null; return b; }
        }

        private void Worker()
        {
            try
            {
                MfNative.CoInitializeEx(IntPtr.Zero, 0);
                int hr = MfNative.MFStartup(MfNative.MF_VERSION, 0);
                if (hr != 0) Log("MFStartup 0x" + hr.ToString("X8"));

                while (!_stopping)
                {
                    SegJob job;
                    lock (_gate)
                    {
                        if (_ready.Count == 0)
                        {
                            Monitor.Wait(_gate, 80);
                            if (_ready.Count == 0) continue;
                        }
                        job = _ready.Dequeue();
                    }
                    DecodeSegment(job);
                }
            }
            catch (Exception ex) { LastError = ex.Message; Log("解码线程异常 " + ex.Message); }
        }

        private void DecodeSegment(SegJob job)
        {
            string path = job.Path;
            IntPtr reader = IntPtr.Zero;
            try
            {
                int hr = MFCreateSourceReaderFromURL(path, IntPtr.Zero, out reader);
                if (hr != 0) { LastError = "打开段 0x" + hr.ToString("X8"); return; }

                var builder = new MediaTypeBuilder();
                try
                {
                    builder.SetGuid(MfIds.MF_MT_MAJOR_TYPE, MfIds.MFMediaType_Video)
                           .SetGuid(MfIds.MF_MT_SUBTYPE, MfIds.MFVideoFormat_NV12);
                    hr = Vt.Fn<DSetCurrentMediaType>(reader, 4)(reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, IntPtr.Zero, builder.Ptr);
                }
                finally { builder.Release(); }
                if (hr != 0) { LastError = "设输出类型 0x" + hr.ToString("X8"); return; }

                if (_w == 0 && TryGetSize(reader, out int w, out int h))
                {
                    _w = w; _h = h; LastWidth = w; LastHeight = h;
                    Log("解码尺寸 " + w + "x" + h);
                }
                if (_w == 0) return;

                var readSample = Vt.Fn<DReadSample>(reader, 6);
                int inSeg = 0;
                int idx = 0;          // 段内帧序号
                // 延迟上限：这一段里比“现在 - TargetLagMs”还早的帧直接跳过，
                // 只跳过开头那一段，之后匀速播，所以延迟不会慢慢涨上去。
                int skip = 0;
                if (FrameIntervalMs > 0 && job.Times != null && job.Times.Length > 0)
                {
                    long cutoff = Environment.TickCount64 - TargetLagMs;
                    while (skip < job.Times.Length && job.Times[skip] < cutoff) skip++;
                    if (skip >= job.Times.Length) skip = job.Times.Length - 1;
                }
                long t0 = Environment.TickCount64;
                int played = 0;
                while (!_stopping)
                {
                    hr = readSample(reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, 0, out int _, out int flags, out long _, out IntPtr sample);
                    if (hr != 0) { LastError = "ReadSample 0x" + hr.ToString("X8"); break; }
                    if (sample == IntPtr.Zero) break;   // 段读完：返回空样本，直接收尾（否则会空转）

                    if (idx < skip) { idx++; Vt.Release(sample); continue; }

                    // 按已播帧号给绝对节拍，整段按真实帧率匀速播放，不会越播越慢
                    long due = t0 + (long)played * FrameIntervalMs;
                    idx++; played++;
                    try
                    {
                        if (FrameIntervalMs > 0)
                        {
                            long waitMs = due - Environment.TickCount64;
                            if (waitMs > 0) Thread.Sleep((int)Math.Min(waitMs, 200));
                        }
                        var bmp = Convert(sample, _w, _h);
                        if (bmp != null)
                        {
                            Frames++;
                            inSeg++;
                            if (job.Times != null && idx - 1 < job.Times.Length && idx > 0)
                                LastLagMs = (int)(Environment.TickCount64 - job.Times[idx - 1]);
                            lock (_frameGate)
                            {
                                if (_latest != null) _latest.Dispose();
                                _latest = bmp;
                            }
                        }
                    }
                    finally { Vt.Release(sample); }
                }
                Segments++;
                if (inSeg == 0) Log("段 " + Path.GetFileName(path) + " 解出 0 帧");
            }
            catch (Exception ex) { LastError = ex.Message; Log("段异常 " + ex.Message); }
            finally
            {
                if (reader != IntPtr.Zero) Vt.Release(reader);
                try { File.Delete(path); } catch { }
            }
        }

        private int _w, _h;

        private static bool TryGetSize(IntPtr reader, out int w, out int h)
        {
            w = h = 0;
            int hr = Vt.Fn<DGetCurrentMediaType>(reader, 3)(reader, MF_SOURCE_READER_FIRST_VIDEO_STREAM, out IntPtr mt);
            if (hr != 0 || mt == IntPtr.Zero) return false;
            try
            {
                var key = MfIds.MF_MT_FRAME_SIZE;
                if (Vt.Fn<DGetUint64>(mt, 5)(mt, ref key, out ulong size) != 0) return false;
                w = (int)(size >> 32); h = (int)(size & 0xFFFFFFFF);
                return w > 0 && h > 0;
            }
            finally { Vt.Release(mt); }
        }

        private Bitmap Convert(IntPtr sample, int w, int h)
        {
            if (Vt.Fn<DGetBufferByIndex>(sample, 37)(sample, 0, out IntPtr pBuf) != 0 || pBuf == IntPtr.Zero) return null;
            try
            {
                if (Vt.Fn<DLock>(pBuf, 0)(pBuf, out IntPtr p, out int _, out int cbCur) != 0) return null;
                try
                {
                    if (cbCur < w * h * 3 / 2) return null;
                    // 解码器输出的缓冲区高度可能按 16 行对齐（例：640×360 实际按 640×368 排布），
                    // 行距按 w 计，多出来的行算作填充，画面内容整体下移 (H2-h) 行。
                    int h2 = h;
                    int extra = cbCur - w * h * 3 / 2;
                    if (extra > 0 && (extra % (w * 3 / 2)) == 0) h2 = h + extra / (w * 3 / 2);
                    int padTop = _padTop;
                    if (h2 > h && padTop < 0) padTop = DetectPadTop(p, w, h2 - h);
                    if (h2 > h && padTop < 0) padTop = 0;
                    return Nv12ToBitmap(p, w, h, h2, padTop < 0 ? 0 : padTop);
                }
                finally { Vt.Fn<DUnlock>(pBuf, 1)(pBuf); }
            }
            finally { Vt.Release(pBuf); }
        }

        private int _padTop = -1;   // 顶部填充行数（-1 表示还没测出来）

        /// <summary>缓冲高度超出画面高度时，量出顶部有多少行填充（全 0 或全 0x10）。</summary>
        private static unsafe int DetectPadTop(IntPtr p, int w, int extraRows)
        {
            byte* y0 = (byte*)p;
            for (int r = 0; r < extraRows; r++)
            {
                byte* row = y0 + (long)r * w;
                bool zero = true;
                for (int x = 0; x < w; x++)
                {
                    byte v = row[x];
                    if (v != 0 && v != 0x10) { zero = false; break; }
                }
                if (!zero) return r;
            }
            return extraRows;
        }

        private static unsafe Bitmap Nv12ToBitmap(IntPtr p, int w, int h, int h2, int pad)
        {
            byte* y0 = (byte*)p + (long)pad * w;
            byte* uvBase = (byte*)p + (long)w * h2 + (long)(pad / 2) * w;
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                byte* uv = uvBase;
                byte* dst = (byte*)d.Scan0;
                for (int y = 0; y < h; y++)
                {
                    byte* row = y0 + y * w;
                    byte* drow = dst + y * d.Stride;
                    int cy = y >> 1;
                    for (int x = 0; x < w; x++)
                    {
                        int cx = x >> 1;
                        int Y = row[x] - 16, U = uv[cy * w + cx * 2] - 128, V = uv[cy * w + cx * 2 + 1] - 128;
                        int r = (298 * Y + 409 * V + 128) >> 8;
                        int g = (298 * Y - 100 * U - 208 * V + 128) >> 8;
                        int b = (298 * Y + 516 * U + 128) >> 8;
                        if (r < 0) r = 0; else if (r > 255) r = 255;
                        if (g < 0) g = 0; else if (g > 255) g = 255;
                        if (b < 0) b = 0; else if (b > 255) b = 255;
                        int o = x * 3;
                        drow[o] = (byte)b; drow[o + 1] = (byte)g; drow[o + 2] = (byte)r;
                    }
                }
            }
            finally { bmp.UnlockBits(d); }
            return bmp;
        }

        public void Stop()
        {
            _stopping = true;
            lock (_gate)
            {
                if (_curFile != null)
                {
                    try { _curFile.Dispose(); } catch { }
                    _curFile = null;
                }
                Monitor.PulseAll(_gate);
            }
        }

        public void Dispose()
        {
            Stop();
            try { _worker.Join(2000); } catch { }
            Bitmap b;
            lock (_frameGate) { b = _latest; _latest = null; }
            if (b != null) b.Dispose();
            try
            {
                foreach (var f in Directory.GetFiles(_dir, "seg_*.ts")) { try { File.Delete(f); } catch { } }
            }
            catch { }
            try { Directory.Delete(_dir, true); } catch { }
        }
    }
}
