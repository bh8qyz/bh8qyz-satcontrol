# 第三方组件与许可证声明（THIRD_PARTY_NOTICES）

本项目主代码以 MIT 许可证发布（见 `LICENSE`）。以下第三方组件的许可证独立于本项目，分发时需同时遵守其条款。

> 说明：SSTV 接收（FM 解调 / VIS 识别 / 逐行解码）与 SSTV 发射（编码）自 V0.0.3 开发版起为**本项目自研实现**，不调用、也不随包分发 QSSTV-Experimental。
>
> 轨道解算自 V0.0.8 起为**本项目自研 SGP4 实现**（`Orbit/SelfSgp4.cs`，含 TLE 解析、传播器、站心方位/仰角/距离），不再引用 Zeptomoby.OrbitTools（此前该库为“仅限非商业使用”授权）。
>
> 视频监控的解码链路自 V0.0.5 起同样为**本项目自研实现**（自研 RTSP 客户端 + 自研 MPEG-TS 封装 + 调用 Windows 自带 Media Foundation 的 H.264 解码器），**不再随包分发 ffmpeg，也不再以子进程方式调用任何外部解码程序**。因此本声明中已不含 ffmpeg / x264 / x265 相关内容，也不再涉及随包分发 LGPL/GPL 二进制的义务。

## 一、NuGet 依赖

| 组件 | 版本 | 许可证 | 版权/作者 | 用途 |
| --- | --- | --- | --- | --- |
| OpenTK.GLControl | 4.0.2 | MIT | OpenTK | 3D 天图 OpenGL 控件 |
| System.IO.Ports | 8.0.0 | MIT | .NET Foundation | 串口通信（电台 / 云台） |
| NAudio | 2.2.1 | MIT | Copyright 2020 Mark Heath | 声卡采集与电平处理 |

> 上表即全部第三方依赖，均为 MIT，无任何非商业限制条款。

### 已移除的依赖（历史说明）
| 组件 | 曾用版本 | 许可证 | 移除版本 | 替代实现 |
| --- | --- | --- | --- | --- |
| Zeptomoby.OrbitTools.Core / .Orbit | 2.1.0 | 非商业使用授权 | V0.0.8 | 自研 SGP4（`Orbit/SelfSgp4.cs`，MIT） |
| QSSTV-Experimental | — | GPL v3 | V0.0.3 | 自研 SSTV 解调/解码/编码（`Sstv/Engine/`，MIT） |
| ffmpeg / ffprobe | — | LGPL/GPL 混合 | V0.0.5 | 自研 RTSP + MPEG-TS + 系统 Media Foundation 解码 |

OrbitTools 的许可证为版权人保留所有权利、仅授权非商业用途；本项目自 V0.0.8 起已完全不再引用其任何代码或二进制，源码与发布包内均不含该库，因此不再受其条款约束。

## 二、随包外部组件

**无。** 本版本发布包不再附带任何外部可执行程序（原 `tools/ffmpeg/` 已整体移除）。

视频监控所需能力全部来自：
1. 本项目自研代码（RTSP 取流、RTP 拆包、MPEG-TS 封装、NV12→RGB 转换）；
2. Windows 操作系统自带的 Media Foundation 组件（`mfplat.dll` / `mfreadwrite.dll` 及其 H.264 解码器）。这些是操作系统的一部分，随 Windows 分发，本项目只调用、不再分发。

## 三、运行时与数据
- 运行环境：.NET 8（运行时及基础库按其各自许可证随附分发）。
- 系统组件：Windows Media Foundation（Windows 自带，仅限 Windows 10/11 使用；非 Windows 平台本功能不可用）。
- 轨道数据：`tle.txt`、`celestrak_amateur.txt` 为公开卫星两行根数（来源 Celestrak / NORAD），使用受其服务条款约束；`satfreq.ini` 为自行整理的频率表。
- SSTV 资源：`sstv_testcard.jpg` 为本项目自行生成的彩条测试卡，无第三方版权。

## 四、许可兼容性说明
- 本项目主代码采用 MIT，宽松、可再分发；剩余第三方组件（OpenTK / NAudio / System.IO.Ports）同为 MIT，条款兼容。自 V0.0.8 移除 OrbitTools 后，本项目已不存在任何非商业限制依赖。
- 移除 ffmpeg 与 OrbitTools 后，本包不再包含任何 LGPL/GPL 二进制，也不含非商业限制组件，分发时的许可证义务仅剩三项 MIT 依赖的署名要求。
- 本声明不构成法律意见；商用或对外大规模分发前，建议逐项对照各许可证原文并咨询专业人士。

## 五、自研视频链路的来源说明

为避免“自研”与“移植他人代码”混淆，此处如实说明实现来源：

- 自研部分：`Video/Auto/RtspClient.cs`（RTSP 协议状态机、Basic/Digest 鉴权、RTP over TCP 拆包、FU-A/STAP-A 重组）、`Video/Auto/TsMuxer.cs`（PAT/PMT/PES/CRC32 封装）、`Video/Auto/TsSegmentDecoder.cs`（按关键帧切段、调用 MF 解码、NV12 转 RGB）、`Video/Auto/RtspVideoEngine.cs`（重连与主备通道切换），均为本项目作者自行编写。
- 外部调用：Windows Media Foundation 的 `MFCreateSourceReaderFromURL` 与系统 H.264 解码器，通过公开 COM 接口调用；接口定义（GUID、虚表槽位）依据微软公开文档，不包含任何第三方源代码。
- 历史说明：V0.0.4 及更早版本通过外部 `ffmpeg.exe` 子进程取流，该组件已在 V0.0.5 完整移除（源码、配置项、文档声明一并清理）。

