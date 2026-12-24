namespace SatControl.Control
{
    /// <summary>
    /// PELCO-D 云台协议：7 字节帧
    /// FF | 地址 | 命令1 | 命令2 | 水平速度 | 垂直速度 | 校验和
    /// 校验和 = (字节1..字节5) 按字节求和后取模 256。
    /// 注意：PELCO-D 只有连续转动与预置位调用，没有绝对方位/仰角指向；
    /// 绝对指向需 GS-232（W 指令）或预置位。
    /// </summary>
    public static class PelcoD
    {
        public const byte Synch = 0xFF;

        // Command2 方向位
        public const byte TiltUp = 0x08;
        public const byte TiltDown = 0x10;
        // 命令2 位定义（Pelco-D 标准）：bit1=右转 0x02，bit2=左转 0x04，bit3=上 0x08，bit4=下 0x10
        public const byte PanRight = 0x02;
        public const byte PanLeft = 0x04;
        public const byte CmdCallPreset = 0x07;

        public static byte[] Frame(byte address, byte cmd1, byte cmd2, byte panSpeed, byte tiltSpeed)
        {
            var f = new byte[7];
            f[0] = Synch;
            f[1] = address;
            f[2] = cmd1;
            f[3] = cmd2;
            f[4] = panSpeed;
            f[5] = tiltSpeed;

            byte sum = 0;
            for (var i = 1; i <= 5; i++) sum += f[i];
            f[6] = (byte)(sum % 256);
            return f;
        }

        public static byte[] Move(byte address, byte direction, byte speed = 0x20)
        {
            return Frame(address, 0x00, direction, speed, speed);
        }

        /// <summary>
        /// 方位/俯仰合并转动：panDir 取 0/PanLeft/PanRight，tiltDir 取 0/TiltUp/TiltDown，
        /// 方向位按位或写入 command2，两轴速度字节分别下发。
        /// </summary>
        public static byte[] MoveCombine(byte address, byte panDir, byte tiltDir, byte panSpeed, byte tiltSpeed)
        {
            byte cmd2 = (byte)(panDir | tiltDir);
            return Frame(address, 0x00, cmd2, panSpeed, tiltSpeed);
        }

        public static byte[] Stop(byte address)
        {
            return Frame(address, 0x00, 0x00, 0x00, 0x00);
        }

        public static byte[] CallPreset(byte address, byte preset)
        {
            return Frame(address, 0x00, CmdCallPreset, 0x00, preset);
        }

        // ---- 位置回传查询（部分球机/云台固件支持） ----
        public const byte CmdQueryPan = 0x53;
        public const byte CmdQueryTilt = 0x54;

        /// <summary>查询云台当前水平（方位）位置。</summary>
        public static byte[] QueryPan(byte address) => Frame(address, 0x00, CmdQueryPan, 0x00, 0x00);

        /// <summary>查询云台当前垂直（仰角）位置。</summary>
        public static byte[] QueryTilt(byte address) => Frame(address, 0x00, CmdQueryTilt, 0x00, 0x00);

        /// <summary>
        /// 解析云台回传帧：FF | AD | 00 | CMD | HIGH | LOW | CHK。
        /// 返回命令字与两字节位置量；校验和通过才返回 true。
        /// </summary>
        public static bool TryParsePosition(byte[] buf, int len, out byte cmd, out int value)
        {
            cmd = 0; value = 0;
            if (buf == null || len < 7) return false;

            for (int i = 0; i <= len - 7; i++)
            {
                if (buf[i] != Synch) continue;
                byte sum = 0;
                for (int k = i + 1; k <= i + 5; k++) sum += buf[k];
                if (sum != buf[i + 6]) continue;

                cmd = buf[i + 3];
                value = buf[i + 4] * 256 + buf[i + 5];
                return true;
            }
            return false;
        }

        /// <summary>水平位置量 0..3600 → 方位度 0..360。</summary>
        public static double PanToDeg(int panRaw) => panRaw / 3600.0 * 360.0;

        /// <summary>垂直位置量 0..1000 → 仰角度 0..90。</summary>
        public static double TiltToDeg(int tiltRaw) => tiltRaw / 1000.0 * 90.0;
    }
}
