# bh8qyz-satcontrol

BH8QYZ 业余卫星追踪软件（SatControl），C# / WinForms / .NET 8，面向个人卫星通联的桌面端。

## 功能

- **轨道解算**：内置 SGP4 两行根数预报，过顶时间、方位/仰角、距离与多普勒
- **3D 天图**：OpenTK 实时星空可视化，卫星轨迹、地面站方向
- **电台 CAT**：串口直控，支持 Icom CI-V（IC-705）等；Split 上下行频率、模式、滤波、CTCSS 亚音
- **云台随动**：PELCO-D 协议 RS485 云台开环跟踪，档位转速标定、前馈提前量、结束自动归位
- **SSTV 接收**：外接 QSSTV 解码子进程，轮询出图与电平指示
- **视频监控**：ffmpeg 拉取 RTSP/HTTP 摄像头画面
- **通联日志**：手工记录 QSO，本地保存，CSV / ADIF 导出

## 环境要求

- Windows 10/11（x86 可运行；工程目标 `net8.0-windows`，平台 x86）
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- 第三方 NuGet 包：OpenTK.GLControl、System.IO.Ports、Zeptomoby.OrbitTools、NAudio（还原时自动获取）

## 构建

```powershell
dotnet build SatControl.csproj -c Release -p:Platform=x86
```

发布自包含可执行文件：

```powershell
dotnet publish SatControl.csproj -c Release -r win-x86 --self-contained true
```

## 目录结构

| 目录 / 文件 | 说明 |
| --- | --- |
| `Control/` | PELCO-D 帧、电台 CAT 协议、通联日志 |
| `Orbit/` | SGP4 解算、3D 天图、Orbitron 读取 |
| `Video/` | RTSP/HTTP 视频取流 |
| `Sstv/` | QSSTV 子进程封装与电平表 |
| `app/` | 程序图标、SSTV 测试卡 |
| `satfreq.ini` | 卫星上下行频率与转发器参数 |
| `tle.txt` | 卫星两行根数 |
| `peizhi.example.ini` | 配置模板，复制为 `peizhi.ini` 后填写 |

## 配置

首次运行前，把 `peizhi.example.ini` 复制为 `peizhi.ini`，填写本机观测站坐标、电台/云台串口号、摄像头地址账号等。`peizhi.ini` 含敏感信息，已被 `.gitignore` 排除，不要提交。

## 外部组件（不随源码分发）

- **QSSTV**：SSTV 解码依赖外部 QSSTV 程序，需自行部署到 `qsstv/` 目录，遵循其 GPL 许可证。
- **ffmpeg**：视频取流依赖 ffmpeg 可执行文件，需自行放置到 `tools/ffmpeg/`。

## 说明

本项目为个人业余无线电自用工具，硬件驱动、标定参数与默认值按本机设备整理，移植到其他电台/云台时需重新标定。软件按"现状"提供，不保证适用于所有设备。

License: 个人学习交流使用；外部组件（QSSTV、ffmpeg、OpenTK、NAudio、OrbitTools 等）遵循各自许可证。
