# bh8qyz-satcontrol

BH8QYZ 业余卫星追踪软件（SatControl），C# / WinForms / .NET 8 桌面端，面向个人卫星通联：轨道解算、3D 天图、电台 CAT 直控、云台随动、SSTV 接收、视频监控与通联日志。

> **许可与合规提示**：本项目自有代码为 MIT；但捆绑了仅可非商业使用的 OrbitTools、GPL v3 的 QSSTV-Experimental、LGPL/GPL 混合的 ffmpeg，**整体不满足 OSI 开源定义，不可自由商用**。详见 [`LICENSE`](LICENSE) 与 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)。

## 功能一览

- **轨道解算**：内置 SGP4 两行根数预报，过顶时间、方位/仰角、距离与多普勒频移
- **3D 天图**：OpenTK 实时星空可视化，卫星轨迹与地面站方向
- **电台 CAT**：串口直控（不依赖 OmniRig），支持 Icom CI-V 与 Yaesu ASCII 两类协议；Split 上下行频率、模式、滤波、CTCSS 发射亚音、S 表读数
- **云台随动**：PELCO-D 协议 RS485 云台开环跟踪，档位转速标定、前馈提前量、结束自动归位
- **SSTV 接收**：外部 QSSTV 子进程解码，后台窗口截屏取帧并轮询出图、电平指示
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

通过外部 **QSSTV-Experimental** 子进程完成解码，本软件只负责启停、后台窗口截屏取帧、轮询落盘图与电平指示。引用方式、上游出处与许可义务见下方"开源组件引用：QSSTV-Experimental"。

## 硬件接线示意

```
┌──────────────────────────────────────────────────┐
│              SatControl 主程序（PC）              │
│              Windows / .NET 8 / x86               │
└──────┬──────────────┬──────────────┬───────────────┘
       │              │              │
  串口1 CAT       串口2 RS485    局域网 WIFI        声卡
       │              │              │              │
┌──────┴─────┐ ┌─────┴──────┐ ┌──┴──────────┐ ┌──┴─────────┐
│ 电台        │ │ 云台 PELCO-D│ │ 摄像头       │ │ USB 声卡   │
│ FT-991A/    │ │ 地址1 9600 │ │ RTSP/HTTP   │ │ ← 音频线   │
│ IC-705      │ │ 8N1 开环   │ │ MJPEG 局域网│ └────────────┘
└────────────┘ └─────────────┘ └─────────────┘
```

| 链路 | 接口 | 说明 |
| --- | --- | --- |
| 电台 CAT | 串口 / USB 转串口 | 软件按协议（Yaesu ASCII / Icom CI-V）读写频率、模式、Split、亚音、S 表；端口与波特率在 `[电台]` 配置 |
| 云台随动 | RS485（USB 转 RS485 适配器） | PELCO-D 地址 `1`、`9600 8N1`，A/B 线勿接反、共地；无位置反馈，开环随动 |
| 摄像头 | 局域网 WIFI | RTSP（ffmpeg 转 MJPEG）或 HTTP MJPEG；地址/账号/密码在 `[视频]` 配置 |
| 音频（SSTV） | 声卡 / USB 音频设备 | 电台发射/接收音频经音频线送入声卡，QSSTV 子进程采集解码 |

> 电台与云台各自占用一个串口；摄像头走网络，不占串口。音频线只在 SSTV 接收时接入。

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

### 外部组件（不随源码仓库分发）

| 组件 | 放置位置 | 许可 |
| --- | --- | --- |
| QSSTV-Experimental 预编译包 | 输出目录 `qsstv/`（`qsstv-experimental.exe` + 运行库 + 许可证） | GPL v3，详见下方说明 |
| ffmpeg 可执行文件 | 输出目录 `ffmpeg.exe` 或 `tools/ffmpeg/ffmpeg.exe` | LGPL/GPL，按 ffmpeg 许可证 |

> 当前 Release 发布包按打包配置随附预编译的 `qsstv/` 与 `tools/ffmpeg/`；源码仓库本身不含这些二进制（已被 `.gitignore` 排除）。其 GPL/LGPL 分发义务、上游源码入口与源码要约见 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) 第五节。

## 开源组件引用：QSSTV-Experimental

本软件的 SSTV 解码能力**不是自研 DSP**，而是调用外部开源程序 **QSSTV-Experimental** 完成。以下为引用关系与合规说明。

### 上游出处与许可证

| 项 | 说明 |
| --- | --- |
| 所使用程序 | QSSTV-Experimental（SSTV / HAMDRM 收发解码） |
| 上游仓库 | https://github.com/jbdubbs/QSSTV-Experimental |
| 原始项目 | QSSTV 9.5.11，作者 Johan Maes（ON4QZ），官网 https://www.qsl.net/o/on4qz |
| 许可证 | **GPL v3**（GNU General Public License v3），与上游一致 |
| 包内随附文件 | `COPYING`（GPL v3 全文）、`THIRD_PARTY_LICENSES.md`（其捆绑的 Qt6、FFTW、Hamlib、图像库等第三方许可清单） |

> 本机 `qsstv/` 目录放置的是 QSSTV-Experimental 的**预编译 Windows 64 位二进制发布包**（含可执行文件、Qt6 与 FFTW 等运行库、用户手册），**不含 QSSTV 源码**；本仓库也未复制其源码。

### 本软件如何调用它

- **外部独立进程**：通过 `Process.Start` 拉起 `qsstv/qsstv-experimental.exe`，与本主程序是进程隔离关系；**不静态/动态链接其代码，也未把其源码编译进本工程**，因此本工程不构成对 QSSTV 的链接或衍生作品。
- **运行方式**：启动其默认 RX 图形窗口后，立即把窗口移到屏幕外隐藏，本软件通过 Win32 查找主窗、截屏取帧，并轮询其落盘 PNG 出图；另有一次子进程调用用于枚举可用 SSTV 模式。
- **音频来源**：QSSTV 直接采集本机声卡/USB 音频设备的电台音频；本软件仅提供电平指示与出图展示。
- **位数说明**：主程序为 x86，但 QSSTV 子进程是独立的 64 位 exe，两者位数互不影响。

### 分发与许可义务

- 本软件按"外部进程调用"方式使用 QSSTV；如随发布包**整体附带** QSSTV 二进制包，须保留 `qsstv/COPYING` 与 `qsstv/THIRD_PARTY_LICENSES.md`，并在文档中注明解码能力来自 QSSTV-Experimental、上游出处与 GPL v3 许可。
- QSSTV 内部捆绑组件（Qt6、FFTW、Hamlib、OpenJPEG、libjpeg、libwebp 等）的许可以其包内 `THIRD_PARTY_LICENSES.md` 为准；再次分发前请通读该文件。
- 源码仓库本身**不包含** QSSTV 二进制包与运行库（已被 `.gitignore` 排除）；当前 Release 发布包按打包配置随附预编译的 `qsstv/` 与 `tools/ffmpeg/`（GPL/LGPL 义务与源码获取见 THIRD_PARTY_NOTICES.md 第五节）。使用者亦可从上游 Releases 自行下载对应 Windows 版本，放入输出目录 `qsstv/`。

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

## 合法使用与免责声明

- 本软件为业余无线电辅助工具，使用者须持有合法业余无线电台执照，并在执照核定的频率、功率与操作权限范围内发射；频率表（`satfreq.ini`）仅为参考，实际使用前须核对国家频率划分、转发器占用情况与多普勒频移；**上行频率为 `0` 的卫星仅可接收，不得发射**。
- 操作发射、设置亚音、触发电台天调等行为的法律后果由操作者自行承担；本软件按"现状（AS IS）"提供，作者不保证其适用于任何设备或场景，亦不承担因违规使用、频率误操作或设备损坏产生的责任。
- 通联记录（QSO）应按业余无线电规则留存；摄像头/视频监控仅可连接你已获授权的设备，不得用于扫描、破解或访问未授权的网络设备。
- 观测站经纬度、串口号、摄像头账号密码等敏感信息只保存在本地 `peizhi.ini`，该文件已被 `.gitignore` 排除，请勿上传或随包分发。

## 许可证与第三方组件

- 主代码：**MIT License**，见 [`LICENSE`](LICENSE)；版权 © 2026 BH8QYZ。
- 第三方组件许可清单、版权归属与合规提示：见 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)。
- 重点注意：轨道解算库 **OrbitTools 仅限非商业使用**（商用需联系作者授权）；SSTV 解码来自 **QSSTV-Experimental（GPL v3）**，以独立外部子进程方式调用；ffmpeg 为 LGPL/GPL 混合。

本项目为个人业余无线电自用工具，硬件驱动、标定参数与默认值按本机设备整理，移植到其他电台/云台时需重新标定。软件按"现状"提供，不保证适用于所有设备；各第三方组件许可证优先于本项目，商用或对外大规模分发前请对照其原文并咨询专业人士。

## 更新记录

### V0.0.3（2026-12-26）
- 新增两张可交互 3D 模型视图：长征运载火箭（含脉动尾焰）与天宫空间站（T 字构型、舱段、太阳翼、对接机构），支持左键拖拽旋转、滚轮缩放。
- 选星面板重构：分组 + 搜索的二级弹窗（模态遮叠、分组默认折叠），支持自定义中继增删、命名与接收亚音配置并持久化。
- 电台 CAT：补充接收解亚音（CTCSS DEC）下发，适配 Yaesu / Icom CI-V；卫星清单、TLE 与频率表扩充对齐；修复星历更新超时提示与弹窗主题。

### V0.0.2（2026-12-25）
- 修复：关闭主窗口后软件进程无法退出的问题。关闭流程中各资源（串口、电台 CAT、云台定时器、视频/ SSTV 子进程）逐项以 try-catch 隔离回收，补停此前遗漏的云台定时器，并兜底退出消息循环；关闭后不再残留后台进程。
- 合规：许可边界、第三方组件声明与免责口径与 V0.0.1 一致，未新增任何对外可商用授权。

### V0.0.1（2026-12-24）
- 首个公开测试版：轨道解算、3D 天图、电台 CAT 直控、云台 PELCO-D 随动、SSTV 接收、视频监控、通联日志（CSV / ADIF 导出）。
