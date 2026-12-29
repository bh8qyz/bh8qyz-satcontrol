## SatControl V0.0.4（2026-12-29）

### 本次重点
- **SSTV 接收 + 发射全部自研**：解码（FM 解调 / VIS 识别 / 逐行解码）与发射（编码 / 键控）都在工程内完成，命名空间 `SatControl.Sstv`，与本项目同为 MIT 许可。**不调用、也不随包分发 QSSTV-Experimental**，`qsstv/` 目录与 737 MB 运行库已彻底删除；解码出图、原始录音与诊断日志统一落在 exe 同目录 `sstv/incoming/`（首次运行自动创建）。
- **SSTV 卡**：标题改为「SSTV 接收和发射」，按钮行「开始接收 / 发射 / 设置」，卡片外框、高度与主界面布局未改动。

### 发射方式（直频 / 异频）
- 发射窗新增「发射方式」单选，右侧实时标出将使用的频率：**直频**用当前下行频率、关 SPLIT、关发射亚音；**异频**用 VFO-A 下行 + VFO-B 上行频率、开 SPLIT、带频道发射亚音。
- 点「开始发射」还会再弹一次深色确认框，写明方式、频率、模式、整帧时长、电平与电台当前 SPLIT 状态，确认后才切频率并键控 PTT。默认直频，选择记在 `peizhi.ini [SSTV] 发射方式`。
- **FT-991A SPLIT 语义修正**：`QS;` 是「快速分裂＝打开异频」而非 toggle（`ST0/ST1/FT0/FT1` 该机一律回 `?;`）；现开=`QS;`、关=`FT2;`，并用 `FT;`（`FT0` 直频 / `FT1` 异频）回读校验。
- **直频发射频率修正**：`QS;` 会给 VFO-B 加 5 kHz 分裂偏移（实测 145.990→145.995，直频时表现为 437.800→437.805），因此直频准备时 VFO-A 与 VFO-B **都**写当前下行频率，发射期间冻结卫星随动推频，结束后把 VFO-B 写回发射前的值。
- **IC-705 也能发射**：CI-V 键控 `1C 00 01 / 1C 00 00`，数据模式映射 FM-D，可读 `15 11` 发射功率；发射窗按当前电台自动选对应 USB 声卡（991A 用 4- 那组、705 用 2- 那组）。

### 界面与细节
- SSTV 发射窗改为非模态、按主窗居中（`CenterParent` 对非模态不生效，改为手动算中心并夹进屏幕工作区），实测两轴中心与主窗一致。
- 确认框按文案长度动态计算宽高，长句不再被裁。
- 电台连接改为「回读频率验证」：串口能开但电台不应答会直接判失败，不再出现假的「电台 已连」；改型号自动带出 COM4/38400、COM9/19200。
- 电平条改读真实 RMS/峰值（不再读外部程序窗口像素）。

### 清理与合规
- 删除源码目录与 bin 下共 4 份 QSSTV-Experimental 程序副本（约 737 MB），数据目录由 `qsstv/incoming/` 改名为 `sstv/incoming/`，历史解码图、原始录音与日志整体迁移，旧目录删除；代码路径与注释同步。
- `THIRD_PARTY_NOTICES.md` 去掉 QSSTV / GPL v3 章节，只剩 OrbitTools（非商业）与 ffmpeg（LGPL/GPL 混合）。

### 运行环境与包内说明
- Windows 10 / 11（x86 进程）；本包为自包含发布包（`win-x86`），无需另装 .NET 运行时。
- 解压后运行 `BH8QYZ的业余卫星追踪软件.exe`；`peizhi.ini` 里的视频地址/账号密码/观测站坐标/串口号/声卡名都是本地敏感信息，**GitHub 发布包内为空占位**（照 `peizhi.example.ini` 填写），本机自用包才带真实配置。
- 随包内容：`BH8QYZ的业余卫星追踪软件.exe` 及运行库、`peizhi.ini`、`satfreq.ini`、`tle.txt`、`sstv_testcard.jpg`、`tools/ffmpeg/`、`LICENSE`、`THIRD_PARTY_NOTICES.md`。**不含 `qsstv/`**。

### 已知遗留
- 轨道解算库 OrbitTools 仍为非商业授权；ffmpeg 未内附官方 COPYING 全文，许可说明指向 https://ffmpeg.org/legal.html 。
- 3D 模型为程序化近似建模（固定管线片元明暗），未含 PBR 纹理与阴影。
- 991A 发射需 MENU 077 FM PKT PORT = USB；IC-705 需 DATA MOD = USB、USB MOD Level≈50%，否则收到的 SSTV 音频会失真或无声。
