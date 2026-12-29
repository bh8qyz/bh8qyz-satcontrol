using System;
using System.IO;

namespace SatControl.Sstv
{
    /// <summary>把 WAV 读成单声道 float 采样，支持 PCM 8/16/24/32bit 与 IEEE float32。</summary>
    internal static class WavReader
    {
        public static float[] Read(string path, out int sampleRate, out int channels)
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 44) throw new InvalidDataException("文件太小，不是有效的 WAV。");
            if (Ascii(data, 0, 4) != "RIFF" || Ascii(data, 8, 4) != "WAVE")
                throw new InvalidDataException("不是 RIFF/WAVE 文件。");

            int pos = 12;
            int fmtTag = 1, ch = 1, rate = 44100, bits = 16, blockAlign = 0;
            int dataPos = -1, dataLen = 0;

            while (pos + 8 <= data.Length)
            {
                string id = Ascii(data, pos, 4);
                int size = BitConverter.ToInt32(data, pos + 4);
                int body = pos + 8;
                if (size < 0) break;
                if (id == "fmt ")
                {
                    fmtTag = BitConverter.ToUInt16(data, body);
                    ch = BitConverter.ToUInt16(data, body + 2);
                    rate = BitConverter.ToInt32(data, body + 4);
                    blockAlign = BitConverter.ToUInt16(data, body + 12);
                    bits = BitConverter.ToUInt16(data, body + 14);
                    if (fmtTag == 0xFFFE && size >= 40)
                        fmtTag = BitConverter.ToUInt16(data, body + 24); // 子格式 GUID 前两字节
                }
                else if (id == "data")
                {
                    dataPos = body;
                    dataLen = Math.Min(size, data.Length - body);
                    if (dataLen > 0) break;
                }
                pos = body + size + (size & 1);
            }

            if (dataPos < 0) throw new InvalidDataException("WAV 中找不到 data 段。");
            if (blockAlign <= 0) blockAlign = ch * (bits / 8);
            if (blockAlign <= 0) throw new InvalidDataException("WAV 块对齐无效。");

            int frames = dataLen / blockAlign;
            float[] mono = new float[frames];
            int bytesPerSample = bits / 8;
            bool isFloat = fmtTag == 3;
            int chan = Math.Max(1, ch);

            for (int i = 0; i < frames; i++)
            {
                double sum = 0;
                int baseIdx = dataPos + i * blockAlign;
                for (int c = 0; c < chan; c++)
                {
                    int o = baseIdx + c * bytesPerSample;
                    if (o + bytesPerSample > data.Length) break;
                    float v;
                    if (isFloat && bytesPerSample == 4) v = BitConverter.ToSingle(data, o);
                    else if (bytesPerSample == 1) v = (data[o] - 128) / 128f;
                    else if (bytesPerSample == 2) v = BitConverter.ToInt16(data, o) / 32768f;
                    else if (bytesPerSample == 3)
                    {
                        int s = data[o] | (data[o + 1] << 8) | (data[o + 2] << 16);
                        if ((s & 0x800000) != 0) s |= unchecked((int)0xFF000000);
                        v = s / 8388608f;
                    }
                    else if (bytesPerSample == 4) v = BitConverter.ToInt32(data, o) / 2147483648f;
                    else v = 0;
                    sum += v;
                }
                mono[i] = (float)(sum / chan);
            }

            sampleRate = rate > 0 ? rate : 44100;
            channels = chan;
            return mono;
        }

        private static string Ascii(byte[] b, int off, int len)
        {
            if (off + len > b.Length) return string.Empty;
            return System.Text.Encoding.ASCII.GetString(b, off, len);
        }
    }
}

