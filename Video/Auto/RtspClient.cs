using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SatControl.Video.Auto
{
    /// <summary>
    /// 自研 RTSP 客户端（纯托管实现，不依赖 ffmpeg / 任何外部库）：
    /// OPTIONS / DESCRIBE / SETUP(TCP interleaved) / PLAY，RTP over TCP 拆包并重组成 H.264 访问单元（Annex-B）。
    /// </summary>
    internal sealed class RtspClient
    {
        private readonly string _url;
        private readonly string _user;
        private readonly string _pwd;
        private TcpClient _tcp;
        private NetworkStream _ns;
        private string _session;
        private int _cseq;
        private int _rtpChannel = -1;
        private string _authHeader;
        private string _videoControl = "";
        private string _pathQuery = "/";
        private byte[] _paramSets;          // SDP sprop-parameter-sets 里的 SPS/PPS（Annex-B）
        private bool _sentParamSets;
        private Thread _thread;
        private Thread _keepAlive;
        private volatile bool _running;
        private readonly object _writeLock = new object();
        private readonly MemoryStream _au = new MemoryStream(256 * 1024);

        public Action<string> Log = delegate { };
        public Action<byte[]> AccessUnit;

        public DateTime LastAuUtc = DateTime.MinValue;
        public int RtpPackets;
        public int Aus;
        public int RtcpReports;
        public string SdpInfo = "";

        public RtspClient(string url, string user, string pwd)
        {
            _url = url;
            _user = user ?? "";
            _pwd = pwd ?? "";
        }

        /// <summary>会话是否还在跑（对端断开或 Abort 后变 false）。</summary>
        public bool Running { get { return _running; } }

        public void Start()
        {
            _running = true;
            _thread = new Thread(Run) { IsBackground = true, Name = "rtsp" };
            _thread.Start();
        }

        public void Abort()
        {
            _running = false;
            try { if (_tcp != null) _tcp.Close(); } catch { }
        }

        private void Run()
        {
            try
            {
                Open();
                Handshake();
                Log("RTSP 握手完成，开始收流");
                _keepAlive = new Thread(KeepAliveLoop) { IsBackground = true, Name = "keepalive" };
                _keepAlive.Start();
                ReadLoop();
                Log("RTSP 读循环结束");
            }
            catch (Exception ex)
            {
                Log("RTSP 异常：" + ex.Message);
            }
            finally
            {
                Close();
            }
        }

        private void Open()
        {
            // 注意：.NET 的 Uri 对 rtsp 协议没有登记默认端口，直接取 uri.Port 会抛 ArgumentOutOfRange。
            // 这里自己解析 host/port，默认 554，并剥离 URL 里可能带的 user:pass@。
            string host, pathQuery;
            int port;
            if (!TryParseRtsp(_url, out host, out port, out pathQuery))
                throw new Exception("RTSP 地址无效：" + _url);
            _pathQuery = pathQuery;
            _tcp = new TcpClient();
            _tcp.NoDelay = true;
            var ar = _tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(6000)) throw new Exception("连接 " + host + ":" + port + " 超时");
            _tcp.EndConnect(ar);
            _tcp.ReceiveTimeout = 8000;
            _tcp.SendTimeout = 8000;
            _ns = _tcp.GetStream();
            Log("TCP 已连接 " + host + ":" + port);
        }

        /// <summary>解析 rtsp://[user:pass@]host[:port]/path?query。</summary>
        private static bool TryParseRtsp(string url, out string host, out int port, out string pathQuery)
        {
            host = ""; port = 554; pathQuery = "/";
            if (string.IsNullOrWhiteSpace(url)) return false;
            var s = url.Trim();
            int scheme = s.IndexOf("://", StringComparison.OrdinalIgnoreCase);
            if (scheme < 0) return false;
            var rest = s.Substring(scheme + 3);
            int slash = rest.IndexOf('/');
            var authority = slash >= 0 ? rest.Substring(0, slash) : rest;
            pathQuery = slash >= 0 ? rest.Substring(slash) : "/";
            int at = authority.LastIndexOf('@');
            if (at >= 0) authority = authority.Substring(at + 1);
            int colon = authority.LastIndexOf(':');
            if (colon > 0)
            {
                host = authority.Substring(0, colon);
                int p;
                if (int.TryParse(authority.Substring(colon + 1), out p) && p > 0 && p < 65536) port = p;
            }
            else
            {
                host = authority;
            }
            return host.Length > 0;
        }

        // ---------------- 握手 ----------------
        private void Handshake()
        {
            if (Request("OPTIONS", _url, null).Code != 200)
                throw new Exception("OPTIONS 失败");

            var desc = Request("DESCRIBE", _url, "Accept: application/sdp\r\n");
            if (desc.Code != 200) throw new Exception("DESCRIBE 返回 " + desc.Code);
            _videoControl = ParseSdp(desc.Body);
            Log("SDP: " + desc.Body.Replace("\r", "").Replace("\n", " | "));

            var setupUrl = _videoControl.Length == 0
                ? _url
                : (_videoControl.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ? _videoControl : _url.TrimEnd('/') + "/" + _videoControl);
            var setup = Request("SETUP", setupUrl, "Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n");
            if (setup.Code != 200) throw new Exception("SETUP 返回 " + setup.Code);

            var sess = setup.Get("session");
            if (!string.IsNullOrEmpty(sess))
            {
                int semi = sess.IndexOf(';');
                _session = semi > 0 ? sess.Substring(0, semi) : sess.Trim();
            }
            var tr = setup.Get("transport");
            int idx = tr.IndexOf("interleaved=", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                int dash = tr.IndexOf('-', idx);
                if (dash > idx)
                {
                    int v;
                    if (int.TryParse(tr.Substring(idx + 12, dash - idx - 12), out v)) _rtpChannel = v;
                }
            }
            if (_rtpChannel < 0) throw new Exception("SETUP 未返回 interleaved 通道");

            var play = Request("PLAY", _url, "Range: npt=0.000-\r\n");
            if (play.Code != 200) throw new Exception("PLAY 返回 " + play.Code);
        }

        private string ParseSdp(string sdp)
        {
            if (string.IsNullOrEmpty(sdp)) return "";
            var lines = sdp.Replace("\r", "").Split('\n');
            bool inVideo = false;
            string control = "";
            var info = new StringBuilder();
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.StartsWith("m="))
                {
                    inVideo = line.StartsWith("m=video");
                    continue;
                }
                if (!inVideo) continue;
                if (line.StartsWith("a=rtpmap:")) info.Append(line.Substring(9) + " ");
                if (line.StartsWith("a=framesize:")) info.Append(line.Substring(13) + " ");
                if (line.StartsWith("a=control:")) control = line.Substring(10).Trim();
                if (line.StartsWith("a=fmtp:")) ParseParamSets(line);
            }
            SdpInfo = info.ToString().Trim();
            return control;
        }

        /// <summary>从 a=fmtp 行解析 sprop-parameter-sets（base64 的 SPS、PPS），拼成 Annex-B。</summary>
        private void ParseParamSets(string line)
        {
            const string key = "sprop-parameter-sets=";
            int i = line.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return;
            var tail = line.Substring(i + key.Length);
            int semi = tail.IndexOf(';');
            if (semi >= 0) tail = tail.Substring(0, semi);
            var parts = tail.Split(',');
            var ms = new MemoryStream();
            foreach (var p in parts)
            {
                var t = p.Trim();
                if (t.Length == 0) continue;
                int pad = t.Length % 4;
                if (pad == 2) t += "==";
                else if (pad == 3) t += "=";
                try
                {
                    var raw = Convert.FromBase64String(t);
                    ms.Write(new byte[] { 0, 0, 0, 1 }, 0, 4);
                    ms.Write(raw, 0, raw.Length);
                }
                catch { }
            }
            if (ms.Length > 0)
            {
                _paramSets = ms.ToArray();
                _sentParamSets = false;
                Log("已从 SDP 取到 SPS/PPS（" + _paramSets.Length + " 字节），将随 AU 前插");
            }
        }

        private static bool HasNal(byte[] data, int type)
        {
            for (int i = 0; i + 4 < data.Length; i++)
            {
                if (data[i] == 0 && data[i + 1] == 0 && (data[i + 2] == 1 || (data[i + 2] == 0 && data[i + 3] == 1)))
                {
                    int hdr = data[i + 2] == 1 ? i + 3 : i + 4;
                    if (hdr < data.Length && (data[hdr] & 0x1F) == type) return true;
                }
            }
            return false;
        }

        private struct Response
        {
            public int Code;
            public string Head;
            public string Body;
            public string Get(string key)
            {
                if (string.IsNullOrEmpty(Head)) return "";
                foreach (var l in Head.Replace("\r", "").Split('\n'))
                {
                    int c = l.IndexOf(':');
                    if (c > 0 && l.Substring(0, c).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                        return l.Substring(c + 1).Trim();
                }
                return "";
            }
        }

        private Response Request(string method, string url, string extraHeaders)
        {
            var r = SendOnce(method, url, extraHeaders, _authHeader);
            if (r.Code == 401 && _user.Length > 0 && _authHeader == null)
            {
                var wa = r.Get("www-authenticate");
                if (wa.Length > 0)
                {
                    _authHeader = BuildAuth(wa, method, url);
                    Log("收到 401，已生成 " + (_authHeader.StartsWith("Digest") ? "Digest" : "Basic") + " 鉴权头");
                    r = SendOnce(method, url, extraHeaders, _authHeader);
                }
            }
            if (r.Code == 401 && _authHeader != null && _authHeader.StartsWith("Digest"))
            {
                // nonce 过期等情况：重新用新 nonce 再试一次
                var wa = r.Get("www-authenticate");
                if (wa.Length > 0)
                {
                    _authHeader = BuildAuth(wa, method, url);
                    r = SendOnce(method, url, extraHeaders, _authHeader);
                }
            }
            return r;
        }

        private Response SendOnce(string method, string url, string extraHeaders, string auth)
        {
            _cseq++;
            var sb = new StringBuilder();
            sb.Append(method).Append(' ').Append(url).Append(" RTSP/1.0\r\n");
            sb.Append("CSeq: ").Append(_cseq).Append("\r\n");
            sb.Append("User-Agent: SatControl/0.0.5\r\n");
            if (!string.IsNullOrEmpty(_session)) sb.Append("Session: ").Append(_session).Append("\r\n");
            if (!string.IsNullOrEmpty(auth)) sb.Append("Authorization: ").Append(auth).Append("\r\n");
            if (!string.IsNullOrEmpty(extraHeaders)) sb.Append(extraHeaders);
            sb.Append("\r\n");
            var bytes = Encoding.UTF8.GetBytes(sb.ToString());
            lock (_writeLock)
            {
                _ns.Write(bytes, 0, bytes.Length);
                _ns.Flush();
            }
            return ReadResponse();
        }

        private Response ReadResponse()
        {
            var head = new StringBuilder();
            while (true)
            {
                int b = _ns.ReadByte();
                if (b < 0) throw new EndOfStreamException("RTSP 连接被关闭");
                if (b == 0x24)   // '$'：穿插的 RTP 包，握手阶段先跳过
                {
                    _ns.ReadByte();
                    int hi = _ns.ReadByte(), lo = _ns.ReadByte();
                    Skip((hi << 8) | lo);
                    continue;
                }
                head.Append((char)b);
                int n = head.Length;
                if (n >= 4 && head[n - 1] == '\n' && head[n - 2] == '\r' && head[n - 3] == '\n' && head[n - 4] == '\r')
                    break;
            }
            var text = head.ToString();
            var lines = text.Replace("\r", "").Split('\n');
            int code = 0;
            if (lines.Length > 0)
            {
                var p = lines[0].Split(' ');
                if (p.Length >= 2) int.TryParse(p[1], out code);
            }
            int bodyLen = 0;
            foreach (var l in lines)
            {
                if (l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(l.Substring(15).Trim(), out bodyLen);
            }
            string body = "";
            if (bodyLen > 0)
            {
                var buf = new byte[bodyLen];
                int got = 0;
                while (got < bodyLen)
                {
                    int n = _ns.Read(buf, got, bodyLen - got);
                    if (n <= 0) break;
                    got += n;
                }
                body = Encoding.UTF8.GetString(buf, 0, got);
            }
            return new Response { Code = code, Head = text, Body = body };
        }

        private void Skip(int n)
        {
            var buf = new byte[Math.Max(n, 0)];
            int got = 0;
            while (got < n)
            {
                int r = _ns.Read(buf, got, n - got);
                if (r <= 0) throw new EndOfStreamException();
                got += r;
            }
        }

        private string BuildAuth(string challenge, string method, string url)
        {
            if (challenge.StartsWith("Basic", StringComparison.OrdinalIgnoreCase))
                return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(_user + ":" + _pwd));

            string realm = Attr(challenge, "realm");
            string nonce = Attr(challenge, "nonce");
            string qop = Attr(challenge, "qop");
            string opaque = Attr(challenge, "opaque");

            var md5 = MD5.Create();
            Func<string, string> H = s => BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").ToLowerInvariant();
            string h, pq;
            int p0;
            if (!TryParseRtsp(url, out h, out p0, out pq)) pq = "/";
            string uriPath = pq;
            string ha1 = H(_user + ":" + realm + ":" + _pwd);
            string ha2 = H(method + ":" + uriPath);
            string nc = "00000001";
            string cnonce = Guid.NewGuid().ToString("N").Substring(0, 8);
            string resp = qop.Length > 0
                ? H(ha1 + ":" + nonce + ":" + nc + ":" + cnonce + ":" + qop.Split(',')[0].Trim() + ":" + ha2)
                : H(ha1 + ":" + nonce + ":" + ha2);

            var sb = new StringBuilder();
            sb.Append("Digest username=\"").Append(_user).Append("\", realm=\"").Append(realm)
              .Append("\", nonce=\"").Append(nonce).Append("\", uri=\"").Append(uriPath)
              .Append("\", response=\"").Append(resp).Append('"');
            if (qop.Length > 0) sb.Append(", qop=").Append(qop.Split(',')[0].Trim()).Append(", nc=").Append(nc).Append(", cnonce=\"").Append(cnonce).Append('"');
            if (opaque.Length > 0) sb.Append(", opaque=\"").Append(opaque).Append('"');
            return sb.ToString();
        }

        private static string Attr(string s, string key)
        {
            int i = s.IndexOf(key + "=", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return "";
            int p = i + key.Length + 1;
            if (p < s.Length && s[p] == '"')
            {
                int e = s.IndexOf('"', p + 1);
                return e > p ? s.Substring(p + 1, e - p - 1) : "";
            }
            int c = s.IndexOf(',', p);
            return (c > p ? s.Substring(p, c - p) : s.Substring(p)).Trim();
        }

        // ---------------- 保活 ----------------
        private void KeepAliveLoop()
        {
            int tick = 0;
            while (_running)
            {
                Thread.Sleep(1000);
                tick++;
                if (tick % 20 != 0) continue;   // 20s 一次
                try
                {
                    if (!string.IsNullOrEmpty(_session))
                    {
                        var sb = new StringBuilder();
                        _cseq++;
                        sb.Append("OPTIONS ").Append(_url).Append(" RTSP/1.0\r\n");
                        sb.Append("CSeq: ").Append(_cseq).Append("\r\n");
                        sb.Append("Session: ").Append(_session).Append("\r\n");
                        if (!string.IsNullOrEmpty(_authHeader)) sb.Append("Authorization: ").Append(_authHeader).Append("\r\n");
                        sb.Append("\r\n");
                        var b = Encoding.UTF8.GetBytes(sb.ToString());
                        lock (_writeLock) { _ns.Write(b, 0, b.Length); }
                    }
                }
                catch { }
            }
        }

        // ---------------- 收流 ----------------
        private void ReadLoop()
        {
            var buf = new byte[64 * 1024];
            while (_running)
            {
                int n = _ns.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                int i = 0;
                while (i < n)
                {
                    if (buf[i] == 0x24 && i + 4 <= n)
                    {
                        int ch = buf[i + 1];
                        int len = (buf[i + 2] << 8) | buf[i + 3];
                        int start = i + 4;
                        if (start + len <= n)
                        {
                            if (ch == _rtpChannel) HandleRtp(buf, start, len);
                            else RtcpReports++;
                            i = start + len;
                        }
                        else
                        {
                            var pkt = new byte[len];
                            int avail = n - start;
                            Array.Copy(buf, start, pkt, 0, avail);
                            int got = avail;
                            while (got < len)
                            {
                                int r = _ns.Read(pkt, got, len - got);
                                if (r <= 0) throw new EndOfStreamException();
                                got += r;
                            }
                            if (ch == _rtpChannel) HandleRtp(pkt, 0, len);
                            else RtcpReports++;
                            i = n;
                        }
                    }
                    else
                    {
                        // 穿插的 RTSP 文本（保活应答等），逐字节跳过
                        i++;
                    }
                }
            }
        }

        private void HandleRtp(byte[] b, int off, int len)
        {
            if (len < 13) return;
            RtpPackets++;
            int cc = b[off] & 0x0F;
            bool extension = (b[off] & 0x10) != 0;
            bool marker = (b[off + 1] & 0x80) != 0;
            int hdr = off + 12 + cc * 4;
            if (extension)
            {
                if (hdr + 4 > off + len) return;
                int extLen = (b[hdr + 2] << 8) | b[hdr + 3];
                hdr += 4 + extLen * 4;
            }
            if (hdr >= off + len) return;
            int plen = off + len - hdr;

            int nal = b[hdr] & 0x1F;
            if (nal >= 1 && nal <= 23)
            {
                WriteStartCode();
                _au.Write(b, hdr, plen);
            }
            else if (nal == 24)   // STAP-A
            {
                int p = hdr + 1;
                int end = hdr + plen;
                while (p + 2 <= end)
                {
                    int size = (b[p] << 8) | b[p + 1];
                    p += 2;
                    if (size <= 0 || p + size > end) break;
                    WriteStartCode();
                    _au.Write(b, p, size);
                    p += size;
                }
            }
            else if (nal == 28)   // FU-A
            {
                if (plen < 3) return;
                bool start = (b[hdr + 1] & 0x80) != 0;
                bool endFu = (b[hdr + 1] & 0x40) != 0;
                int type = b[hdr + 1] & 0x1F;
                if (start)
                {
                    WriteStartCode();
                    byte h = (byte)((b[hdr] & 0xE0) | type);
                    _au.WriteByte(h);
                    _au.Write(b, hdr + 2, plen - 2);
                }
                else
                {
                    _au.Write(b, hdr + 2, plen - 2);
                }
                if (endFu && marker) FlushAu();
                return;
            }
            else
            {
                // 其它类型（STAP-B/FU-B 等）暂不处理
                return;
            }

            if (marker) FlushAu();
        }

        private void WriteStartCode()
        {
            _au.WriteByte(0);
            _au.WriteByte(0);
            _au.WriteByte(0);
            _au.WriteByte(1);
        }

        private void FlushAu()
        {
            if (_au.Length < 8) { _au.SetLength(0); return; }
            var au = _au.ToArray();
            _au.SetLength(0);

            // 相机通常只在 SDP 给出 SPS/PPS，码流里不带：首个 AU 与每个 IDR 前补上
            if (_paramSets != null && !HasNal(au, 7) && (HasNal(au, 5) || !_sentParamSets))
            {
                var merged = new byte[_paramSets.Length + au.Length];
                Buffer.BlockCopy(_paramSets, 0, merged, 0, _paramSets.Length);
                Buffer.BlockCopy(au, 0, merged, _paramSets.Length, au.Length);
                au = merged;
                _sentParamSets = true;
            }

            Aus++;
            LastAuUtc = DateTime.UtcNow;
            var h = AccessUnit;
            if (h != null)
            {
                try { h(au); } catch { }
            }
        }

        private void Close()
        {
            _running = false;
            try { if (_tcp != null) _tcp.Close(); } catch { }
            try { if (_ns != null) _ns.Dispose(); } catch { }
        }
    }
}
