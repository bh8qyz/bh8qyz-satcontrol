# bh8qyz-satcontrol

BH8QYZ 业余卫星追踪软件（SatControl），C# / WinForms / .NET 8 桌面端，面向个人卫星通联：轨道解算、3D 天图、电台 CAT 直控、云台随动、SSTV 接收、视频监控与通联日志。

## 功能一览

- **轨道解算**：内置 SGP4 两行根数预报，过顶时间、方位/仰角、距离与多普勒频移
- **3D 天图**：OpenTK 实时星空可视化，卫星轨迹与地面站方向
- **电台 CAT**：串口直控（不依赖 OmniRig），支持 Icom CI-V 与 Yaesu ASCII 两类协议；Split 上下行频率、模式、滤波、CTCSS 发射亚音、S 表读数
- **云台随动**：PELCO-D 协议 RS485 云台开环跟踪，档位转速标定、前馈提前量、结束自动归位
- **SSTV 接收**：外接 QSSTV 解码子进程（headless 监听），轮询出图与电平指示
- **视频监控**：ffmpeg 拉取 RTSP（H.264/H.265 → MJPEG），或直接读取 HTTP MJPEG 流
- **通联日志**：手工记录 QSO，本地保存，CSV / ADIF 导出

## 运行环境

| 项 | 要求 |
| --- | --- |
| 操作系统 | Windows 10 / 11（x86 进程，兼容部分 32 位串口库） |
| 运行时 | .NET 8（自包含发布包可不带运行时；自行编译需 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)） |
| 串口 | 电台、云台各占用一个串口（USB 转串口亦可） |
| 声卡 | SSTV 接收需把电台音频送入声卡/USB 音频设备 |
| 屏幕 | 程序为 PerMonitorV2 高 DPI 感知 |

### NuGet 依赖（还原时自动获取）

| 包 | 版本 | 用途 |
| --- | --- | --- |
| OpenTK.GLControl | 4.0.2 | 3D 天图 OpenGL 控件 |
| System.IO.Ports | 8.0.0 | 串口通信（电台 / 云台） |
| Zeptomoby.OrbitTools.Core | 2.1.0 | SGP4 轨道解算核心 |
| Zeptomoby.OrbitTools.Orbit | 2.1.0 | 轨道预报模型 |
| NAudio | 2.2.1 | 声卡采集与电平处理 |

## 硬件支持

### 电台（CAT）

电台通过串口直连，协议、端口、波特率在 `peizhi.ini` 的 `[电台]` 分组配置。

| 协议 | 代表机型 | 指令风格 | 已实现能力 |
| --- | --- | --- | --- |
| Yaesu ASCII | FT-991A / FT-891 | ASCII 指令 `FA/MD/SM…;` | 频率、模式、Split、滤波、CTCSS 发射亚音、S 表读数 |
| Icom CI-V | IC-705（CI-V 地址 `A4h`） | 二进制帧 `FE FE 地址 地址 指令 … FD` | 频率、模式、Split、CTCSS 发射亚音、S 表读数 |

说明：
- Split 下 VFO-A 为接收、VFO-B 为发射；软件按逻辑槽缓存频率，避免重复切换 VFO。
- CI-V 通道目前仅实现频率/模式/S 表/亚音，发射功率、增益、静噪、VOX 等表计读取尚未实现（返回空）。
- CTCSS 目前为**发射亚音（ENC）**；接收亚音未单独设置。

### 云台（PELCO-D / RS485）

云台通过 RS485 串口连接，协议为标准 PELCO-D 7 字节帧（同步 `0xFF`、地址、命令1/2、水平/垂直速度、校验和）。

| 配置项 | 本机参考值 | 说明 |
| --- | --- | --- |
| 协议地址 | `1` | PELCO-D 地址位，与云台拨码/菜单一致 |
| 串口波特率 | `9600` | 见 `[串口]` 分组 |
| 水平行程 | `355°` | 本机水平一圈约 38 秒（开环） |
| 垂直行程 | `90°` | 俯仰 0° → 90° 约 60 秒（开环） |
| 水平限位 | `319° ~ 324°` | 本机盲区区间，归位方位 324° |
| 角速度 | 水平 `9.09°/s`、垂直 `1.50°/s` | 由实测档位转速表折算 |
| 提前量 | `0.30 s` | 前馈提前量，补偿开环滞后 |
| 归位预置位 | `1` | 过境结束自动归位调用的预置位 |

> **重要**：本云台**没有位置反馈（开环）**，角度靠指令时长与恒速折算。上表数值是按本机这台云台实测标定的；换用其他云台、更换安装方向或限位后，必须重新做测速标定（软件内测速标定页按各档位实测转速录入），否则会出现跟踪偏大/过顶。

### 摄像头

- **RTSP 球机**：ffmpeg 子进程把 H.264/H.265 流转成 MJPEG 帧，带断线看门狗自动重连。
- **HTTP MJPEG**：直连摄像头 Web/MJPEG 地址，Basic 认证。
- 地址、账号、密码在 `peizhi.ini` 的 `[视频]` 分组填写（不入仓）。

### SSTV 接收

依赖外部 **QSSTV（headless 监听模式）** 作为解码子进程，软件只负责启停、轮询出图与电平指示。详见下方"外部组件"。

## 引用的资源文件

### 随仓库分发（可直接查看/修改）

| 文件 | 说明 |
| --- | --- |
| `satfreq.ini` | 卫星上下行频率、转发器与亚音参数；显示名须与 TLE 一致 |
| `tle.txt` | 卫星两行根数（TLE）；可在软件内从 Celestrak 在线合并更新 |
| `celestrak_amateur.txt` | 业余卫星 TLE 参考备份 |
| `app/app.ico` | 程序图标（嵌入资源） |
| `app/sstv_testcard.jpg` | SSTV 待机占位测试卡 |
| `peizhi.example.ini` | 配置模板，复制为 `peizhi.ini` 后填写 |

### 需要自行部署（不随源码分发）

| 组件 | 放置位置 | 许可 |
| --- | --- | --- |
| QSSTV（Experimental） | 输出目录 `qsstv/` | GPL，遵循其许可证与随附第三方声明 |
| ffmpeg 可执行文件 | 输出目录 `ffmpeg.exe` 或 `tools/ffmpeg/ffmpeg.exe` | LGPL/GPL，按 ffmpeg 许可证 |

> 摄像头账号密码、观测站经纬度、设备串口号等敏感信息只写在本地 `peizhi.ini`，已被 `.gitignore` 排除，不会提交到公开仓库。

## 目录结构

| 目录 / 文件 | 说明 |
| --- | --- |
| `Control/` | PELCO-D 帧构造与解析、电台 CAT 协议、通联日志 |
| `Orbit/` | SGP4 解算、3D 天图、Orbitron 数据读取 |
| `Video/` | RTSP / HTTP MJPEG 视频取流 |
| `Sstv/` | QSSTV 子进程封装与电平表 |
| `app/` | 程序图标、SSTV 测试卡 |
| `SatControl.csproj` | 工程定义与外部组件打包规则 |

## 配置说明

首次运行前，把 `peizhi.example.ini` 复制为 `peizhi.ini`，按本机实际填写：

- `[观测站]`：纬度、经度、海拔（本地敏感数据，不入仓）
- `[电台]`：型号、协议（Icom / Yaesu）、串口、波特率、CI-V 编号
- `[串口]`：云台串口与波特率
- `[云台]`：地址、行程/限位、角速度、档位转速、提前量、归位设置
- `[视频]`：流地址、账号、密码、是否实时流
- `[台站]`：本站呼号

## 构建与发布

```powershell
# 编译（Release，x86）
dotnet build SatControl.csproj -c Release -p:Platform=x86

# 发布自包含可执行文件（不带 .NET 运行时）
dotnet publish SatControl.csproj -c Release -r win-x86 --self-contained true
```

发布后把 `qsstv/`、`tools/ffmpeg/` 等外部组件放到输出目录对应位置。

## 说明

本项目为个人业余无线电自用工具，硬件驱动、标定参数与默认值按本机设备整理，移植到其他电台/云台时需重新标定。软件按"现状"提供，不保证适用于所有设备。

License: 个人学习交流使用；外部组件（QSSTV、ffmpeg、OpenTK、NAudio、OrbitTools 等）遵循各自许可证。
