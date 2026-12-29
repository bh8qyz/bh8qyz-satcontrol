using System;
using System.Runtime.InteropServices;

namespace SatControl.Video.Auto
{
    // ===================== Media Foundation 原生入口（仅解码链路实际用到的部分） =====================
    internal static class MfNative
    {
        public const int MF_VERSION = 0x20070;             // MF_SDK_VERSION<<16 | MF_API_VERSION

        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFStartup(int Version, int dwFlags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        public static extern int MFCreateMediaType(out IntPtr ppMFType);

        [DllImport("ole32.dll", ExactSpelling = true)]
        public static extern int CoInitializeEx(IntPtr pvReserved, int dwCoInit);
    }

    internal static class MfIds
    {
        public static readonly Guid MFMediaType_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
        public static readonly Guid MFVideoFormat_NV12 = new Guid("3231564E-0000-0010-8000-00AA00389B71");

        public static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        public static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652C33D-D6B2-4012-B834-72030849A37D");
    }

    // ===================== COM 虚表调用（按槽位，避开 IID 推断风险） =====================
    internal static class Vt
    {
        public static T Fn<T>(IntPtr obj, int ifaceIndex) where T : Delegate
        {
            var vtbl = Marshal.ReadIntPtr(obj);
            var fn = Marshal.ReadIntPtr(vtbl, (3 + ifaceIndex) * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer<T>(fn);
        }

        public static void Release(IntPtr obj)
        {
            if (obj == IntPtr.Zero) return;
            var vtbl = Marshal.ReadIntPtr(obj);
            var fn = Marshal.GetDelegateForFunctionPointer<DRelease>(Marshal.ReadIntPtr(vtbl, 2 * IntPtr.Size));
            fn(obj);
        }
    }

    internal delegate int DRelease(IntPtr self);
    // IMFAttributes 槽位：19 SetUINT64 / 21 SetGUID / 5 GetUINT64
    internal delegate int DSetUint64(IntPtr self, ref Guid key, ulong val);
    internal delegate int DSetGuid(IntPtr self, ref Guid key, ref Guid val);
    internal delegate int DGetUint64(IntPtr self, ref Guid key, out ulong val);
    // IMFSourceReader 槽位：4 = SetCurrentMediaType / 3 = GetCurrentMediaType / 6 = ReadSample
    internal delegate int DSetCurrentMediaType(IntPtr self, int streamIndex, IntPtr reserved, IntPtr mediaType);
    internal delegate int DGetCurrentMediaType(IntPtr self, int streamIndex, out IntPtr mediaType);
    internal delegate int DReadSample(IntPtr self, int streamIndex, int flags, out int actualIndex, out int streamFlags, out long time, out IntPtr sample);
    // IMFSample 槽位 30+7 = GetBufferByIndex
    internal delegate int DGetBufferByIndex(IntPtr self, int index, out IntPtr buffer);
    // IMFMediaBuffer 槽位：0 Lock / 1 Unlock
    internal delegate int DLock(IntPtr self, out IntPtr ppb, out int cbMax, out int cbCurrent);
    internal delegate int DUnlock(IntPtr self);

    /// <summary>媒体类型属性读写小工具（走 IMFAttributes 槽位）。</summary>
    internal sealed class MediaTypeBuilder
    {
        public IntPtr Ptr { get; private set; }

        public MediaTypeBuilder()
        {
            int hr = MfNative.MFCreateMediaType(out IntPtr p);
            if (hr != 0) throw new Exception("MFCreateMediaType 失败 0x" + hr.ToString("X8"));
            Ptr = p;
        }

        public MediaTypeBuilder SetGuid(Guid key, Guid val)
        {
            var f = Vt.Fn<DSetGuid>(Ptr, 21);
            int hr = f(Ptr, ref key, ref val);
            if (hr != 0) throw new Exception("SetGUID 失败 0x" + hr.ToString("X8"));
            return this;
        }

        public MediaTypeBuilder SetU64(Guid key, ulong val)
        {
            var f = Vt.Fn<DSetUint64>(Ptr, 19);
            int hr = f(Ptr, ref key, val);
            if (hr != 0) throw new Exception("SetUINT64 失败 0x" + hr.ToString("X8"));
            return this;
        }

        public MediaTypeBuilder SetSize(int w, int h)
        {
            return SetU64(MfIds.MF_MT_FRAME_SIZE, ((ulong)(uint)w << 32) | (uint)h);
        }

        public void Release()
        {
            Vt.Release(Ptr);
            Ptr = IntPtr.Zero;
        }
    }
}
