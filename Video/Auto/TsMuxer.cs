using System;
using System.Collections.Generic;

namespace SatControl.Video.Auto
{
    /// <summary>
    /// 极简 MPEG-TS 封装（纯 C#，不依赖 ffmpeg）。
    /// 把 RTSP 侧重组好的 H.264 Annex-B 访问单元（AU）打成 TS 包：PAT + PMT + 单路 H.264 PES。
    /// 目的：让 Windows Media Foundation 自带的 MPEG-TS 解析 + H.264 解码器接手解码。
    /// </summary>
    internal sealed class TsMuxer
    {
        public const int TsPacketSize = 188;
        private const int PidPat = 0x0000;
        private const int PidPmt = 0x1000;
        private const int PidVideo = 0x0100;
        private const int StreamIdVideo = 0xE0;
        private const int StreamTypeH264 = 0x1B;

        private int _ccPat = -1;
        private int _ccPmt = -1;
        private int _ccVideo = -1;
        private bool _psiSent;
        private long _lastPsiPts = long.MinValue;

        /// <summary>把一帧（一个 AU，Annex-B，含 00 00 01/00 00 00 01 起始码）打成 TS。</summary>
        public byte[] WriteAu(byte[] au, bool keyFrame, long pts90k)
        {
            if (au == null || au.Length == 0) return new byte[0];
            var outBuf = new List<byte>(au.Length + 512);

            // PSI：开头一次，之后每 1 秒（90k 单位）或每关键帧补一次，方便中途接入
            if (!_psiSent || pts90k - _lastPsiPts >= 90000 || keyFrame)
            {
                WritePat(outBuf);
                WritePmt(outBuf);
                _psiSent = true;
                _lastPsiPts = pts90k;
            }

            WritePes(outBuf, au, keyFrame, pts90k);
            return outBuf.ToArray();
        }

        // ---------------- PAT / PMT ----------------
        private void WritePat(List<byte> outBuf)
        {
            var sec = new List<byte>();
            sec.Add(0x00);                       // table_id = PAT
            sec.Add(0xB0);                       // section_syntax_indicator=1, '0', '11', 长度高 4 位（稍后回填）
            sec.Add(0x00);                       // 长度低 8 位（回填）
            sec.Add(0x00); sec.Add(0x01);        // transport_stream_id
            sec.Add(0xC1);                       // version 0, current_next=1
            sec.Add(0x00);                       // section_number
            sec.Add(0x00);                       // last_section_number
            sec.Add(0x00); sec.Add(0x01);        // program_number = 1
            sec.Add((byte)(0xE0 | (PidPmt >> 8)));
            sec.Add((byte)(PidPmt & 0xFF));

            int sectionLen = 5 + 4 + 4;          // 固定 5 + 一个节目 4 + CRC 4 = 13
            sec[1] = (byte)(0xB0 | ((sectionLen >> 8) & 0x0F));
            sec[2] = (byte)(sectionLen & 0xFF);
            AppendCrc(sec);
            WriteSection(outBuf, PidPat, sec, ref _ccPat);
        }

        private void WritePmt(List<byte> outBuf)
        {
            var sec = new List<byte>();
            sec.Add(0x02);                       // table_id = PMT
            sec.Add(0xB0);
            sec.Add(0x00);
            sec.Add(0x00); sec.Add(0x01);        // program_number
            sec.Add(0xC1);
            sec.Add(0x00);
            sec.Add(0x00);
            sec.Add((byte)(0xE0 | (PidVideo >> 8)));  // PCR_PID
            sec.Add((byte)(PidVideo & 0xFF));
            sec.Add(0xF0); sec.Add(0x00);        // program_info_length = 0
            sec.Add((byte)StreamTypeH264);       // stream_type = H.264
            sec.Add((byte)(0xE0 | (PidVideo >> 8)));
            sec.Add((byte)(PidVideo & 0xFF));
            sec.Add(0xF0); sec.Add(0x00);        // ES_info_length = 0

            int sectionLen = 9 + 5 + 4;          // 固定 9 + 每流 5 + CRC 4
            sec[1] = (byte)(0xB0 | ((sectionLen >> 8) & 0x0F));
            sec[2] = (byte)(sectionLen & 0xFF);
            AppendCrc(sec);
            WriteSection(outBuf, PidPmt, sec, ref _ccPmt);
        }

        /// <summary>把 PSI 段装进 TS 包（PUSI + 指针字段 0x00 + 段 + 0xFF 填充）。</summary>
        private static void WriteSection(List<byte> outBuf, int pid, List<byte> section, ref int cc)
        {
            var payload = new List<byte>(section.Count + 1) { 0x00 };  // pointer_field
            payload.AddRange(section);

            int offset = 0;
            bool first = true;
            while (offset < payload.Count)
            {
                cc = (cc + 1) & 0x0F;
                var pkt = new byte[TsPacketSize];
                pkt[0] = 0x47;
                pkt[1] = (byte)((first ? 0x40 : 0x00) | ((pid >> 8) & 0x1F));
                pkt[2] = (byte)(pid & 0xFF);
                pkt[3] = (byte)(0x10 | cc);

                int room = TsPacketSize - 4;
                int take = Math.Min(room, payload.Count - offset);
                for (int i = 0; i < take; i++) pkt[4 + i] = payload[offset + i];
                for (int i = take; i < room; i++) pkt[4 + i] = 0xFF;

                outBuf.AddRange(pkt);
                offset += take;
                first = false;
            }
        }

        // ---------------- PES ----------------
        private void WritePes(List<byte> outBuf, byte[] au, bool keyFrame, long pts)
        {
            var pes = new List<byte>(au.Length + 32);
            pes.Add(0x00); pes.Add(0x00); pes.Add(0x01);          // 起始码前缀
            pes.Add((byte)StreamIdVideo);                          // 视频流
            pes.Add(0x00);                                         // PES_packet_length = 0（视频允许）
            pes.Add(0x00);
            pes.Add(0x80);                                         // '10' + 无加扰
            pes.Add(0x80);                                         // 只有 PTS
            pes.Add(0x05);                                         // 头部数据长度 = 5
            // PTS（33 位，5 字节，带 marker 位）
            pes.Add((byte)(0x21 | (((pts >> 30) & 0x07) << 1)));
            pes.Add((byte)((pts >> 22) & 0xFF));
            pes.Add((byte)(0x01 | (((pts >> 15) & 0x7F) << 1)));
            pes.Add((byte)((pts >> 7) & 0xFF));
            pes.Add((byte)(0x01 | ((pts & 0x7F) << 1)));
            pes.AddRange(au);

            int offset = 0;
            bool first = true;
            while (offset < pes.Count)
            {
                _ccVideo = (_ccVideo + 1) & 0x0F;

                bool needPcr = first;
                int remaining = pes.Count - offset;
                int payload = Math.Min(184 - (needPcr ? 8 : 0), remaining);
                int afTotal = 184 - payload;          // 0 = 不用自适应字段

                var pkt = new byte[TsPacketSize];
                pkt[0] = 0x47;
                pkt[1] = (byte)((first ? 0x40 : 0x00) | ((PidVideo >> 8) & 0x1F));
                pkt[2] = (byte)(PidVideo & 0xFF);
                pkt[3] = (byte)((afTotal > 0 ? 0x20 : 0x00) | 0x10 | _ccVideo);

                int p = 4;
                if (afTotal > 0)
                {
                    pkt[p++] = (byte)(afTotal - 1);     // adaptation_field_length
                    if (afTotal >= 2)
                    {
                        int flagsPos = p++;
                        byte flags = 0;
                        if (needPcr) flags |= 0x10;                       // PCR_flag
                        if (needPcr && keyFrame) flags |= 0x40;           // random_access_indicator
                        pkt[flagsPos] = flags;
                        if (needPcr)
                        {
                            long basePcr = pts;
                            int ext = 0;
                            pkt[p++] = (byte)((basePcr >> 25) & 0xFF);
                            pkt[p++] = (byte)((basePcr >> 17) & 0xFF);
                            pkt[p++] = (byte)((basePcr >> 9) & 0xFF);
                            pkt[p++] = (byte)((basePcr >> 1) & 0xFF);
                            pkt[p++] = (byte)(((basePcr & 0x01) << 7) | 0x7E | ((ext >> 8) & 0x01));
                            pkt[p++] = (byte)(ext & 0xFF);
                        }
                        while (p < 4 + afTotal) pkt[p++] = 0xFF;          // stuffing
                    }
                }

                for (int i = 0; i < payload; i++) pkt[p + i] = pes[offset + i];
                outBuf.AddRange(pkt);
                offset += payload;
                first = false;
            }
        }

        // ---------------- CRC32（MPEG-2） ----------------
        private static void AppendCrc(List<byte> data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (var b in data)
            {
                crc ^= (uint)b << 24;
                for (int i = 0; i < 8; i++)
                    crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
            }
            data.Add((byte)((crc >> 24) & 0xFF));
            data.Add((byte)((crc >> 16) & 0xFF));
            data.Add((byte)((crc >> 8) & 0xFF));
            data.Add((byte)(crc & 0xFF));
        }
    }
}
