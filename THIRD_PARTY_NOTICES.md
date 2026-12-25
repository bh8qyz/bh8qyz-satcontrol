# 第三方组件与许可证声明（THIRD_PARTY_NOTICES）

本项目主代码以 MIT 许可证发布（见 `LICENSE`）。以下第三方组件的许可证独立于本项目，分发时需同时遵守其条款。

## 一、NuGet 依赖

| 组件 | 版本 | 许可证 | 版权/作者 | 用途 |
| --- | --- | --- | --- | --- |
| OpenTK.GLControl | 4.0.2 | MIT | OpenTK | 3D 天图 OpenGL 控件 |
| System.IO.Ports | 8.0.0 | MIT | .NET Foundation | 串口通信（电台 / 云台） |
| NAudio | 2.2.1 | MIT | Copyright 2020 Mark Heath | 声卡采集与电平处理 |
| Zeptomoby.OrbitTools.Core | 2.1.0 | **非商业使用授权**（见下） | Copyright © 2003-2011 Michael F. Henry | SGP4/SDP4 轨道解算 |
| Zeptomoby.OrbitTools.Orbit | 2.1.0 | **非商业使用授权**（见下） | Copyright © 2003-2011 Michael F. Henry | 轨道预报模型 |

### OrbitTools 许可说明（重点）
OrbitTools 并非标准开源许可证：版权人保留所有权利（All rights reserved），**仅授权非商业用途**（non-commercial purposes only）。
- 个人业余无线电、研究、非商业演示使用：符合其授权范围。
- 若将本软件或其轨道解算能力用于收费、商业产品、集成进商业系统等任何商业场景，须先联系作者取得商用授权：http://www.zeptomoby.com/satellites/

## 二、随包外部组件

### QSSTV-Experimental（SSTV 解码）
- 许可证：**GPL v3**
- 上游：https://github.com/jbdubbs/QSSTV-Experimental
- 原始项目：QSSTV 9.5.11，作者 Johan Maes（ON4QZ），https://www.qsl.net/o/on4qz
- 集成方式：本软件以**独立外部子进程**方式调用，未静态/动态链接其代码、未将其源码编译进主程序。
- 包内随附：`qsstv/COPYING`（GPL v3 全文）、`qsstv/THIRD_PARTY_LICENSES.md`（其捆绑的 Qt6、FFTW、Hamlib、图像库等许可清单）。
- 注意：若将来将 QSSTV 代码并入主程序、与其链接或形成衍生作品，将触发 GPL v3 对应开源义务。

### ffmpeg（RTSP 取流）
- 许可证：**LGPL 2.1/3 与 GPL 混合**，具体以所用预编译构建为准；包内附带的 x264、x265 编解码库为 **GPL**。
- 官方许可说明：https://ffmpeg.org/legal.html
- 集成方式：外部可执行程序与运行库，随包位于 `tools/ffmpeg/`。
- 合规提示：若所用构建含 GPL 组件，分发需提供对应源码；LGPL 部分应允许用户替换其库。本包使用预编译构建，未内附 ffmpeg COPYING 全文，分发前请对照官方仓库确认对应许可证与源码获取方式。

## 三、运行时与数据
- 运行环境：.NET 8（运行时及基础库按其各自许可证随附分发）。
- 轨道数据：`tle.txt`、`celestrak_amateur.txt` 为公开卫星两行根数（来源 Celestrak / NORAD），使用受其服务条款约束；`satfreq.ini` 为自行整理的频率表。

## 四、许可兼容性说明
- 本项目主代码采用 MIT，宽松、可再分发；但上述第三方组件各自的许可证优先于本声明，尤其 **OrbitTools 的非商业限制** 与 **QSSTV 的 GPL v3** 需单独遵守。
- 本声明不构成法律意见；商用或对外大规模分发前，建议逐项对照各许可证原文并咨询专业人士。

## 五、随发布包分发的 GPL/LGPL 义务与源码获取

本项目的 Release 发布包除主程序外，还随附以下独立外部二进制组件（位于 `qsstv/`、`tools/ffmpeg/`）。主程序以独立子进程/外部可执行程序方式调用，未与其静态/动态链接，主代码不构成这些组件的衍生作品；但**随包分发这些二进制本身**仍须履行其对应许可证义务。

### 5.1 随包组件与上游源码入口

| 随包组件 | 许可证 | 上游源码 / 构建入口 |
| --- | --- | --- |
| QSSTV-Experimental（`qsstv/`） | GPL v3 | https://github.com/jbdubbs/QSSTV-Experimental ；原始 QSSTV 9.5.11 作者 ON4QZ |
| ffmpeg（`tools/ffmpeg/ffmpeg.exe` 及运行库） | LGPL 2.1/3 与 GPL 混合 | 官方下载 https://ffmpeg.org/download.html ；源码仓库 https://git.ffmpeg.org/ffmpeg.git |
| x264 编码库（ffmpeg 构建内，GPL） | GPL | https://code.videolan.org/videolan/x264 |
| x265 编码库（ffmpeg 构建内，GPL） | GPL | https://bitbucket.org/multicoreware/x265_git |

### 5.2 源码要约（GPL v3 §6）

本发布包未内附上述 GPL/LGPL 组件的完整源码。自本版本发布之日起 **3 年内**，任何获取本发布包的人，均可通过仓库 Issues 联系作者（BH8QYZ），免费获取与本包所分发二进制对应的完整机器可读源码（或提供获取该源码所需的上游提交版本、构建清单与依赖说明）；LGPL 部分允许用户自行替换其运行库。

### 5.3 随包许可文件
- `qsstv/COPYING`：QSSTV-Experimental 的 GPL v3 全文；
- `qsstv/THIRD_PARTY_LICENSES.md`：其捆绑 Qt6、FFTW、Hamlib、图像库等许可清单；
- `tools/ffmpeg/NOTICE.txt`：ffmpeg 许可说明；分发前应补充对应 COPYING / LGPL 文本。
