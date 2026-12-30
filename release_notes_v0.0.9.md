# SatControl V0.0.9 更新说明（测试版）

本版是一次「体检后治疗」：按上一轮体检结论，把 13 项安全、可靠性与功能缺口一次修完。**界面布局、卡片尺寸、按钮位置一律未动**，唯一新增的视觉元素是「过境预报」卡标题栏右侧的星历天数小标签。

## 一、安全与可靠性

1. **发射中不会被留在发射态**
   - `Control/RadioCat.cs` 新增 `_pttOn` 标志，`SetPtt` 的两条成功路径（Icom CI-V 键控、Yaesu `TX1`/`TX0`）都置位，对外暴露 `PttOn`。
   - `DisconnectInternal()` 开头先补发一次松键（CI-V `1C 00 00` / Yaesu `TX0`）再关串口，日志记 `断开前补发松键`。断 USB、电台掉线、手动断开都不会把电台挂在发射态。
2. **发射中点关闭会被拦一次**
   - 主窗体新增 `_sstvTxActive`，发射线程 `try/finally` 置位与复位；`OnFormClosing` 在 `_sstvTxActive || PttOn` 时弹深色确认框「正在发射，退出会立刻停止发射并松开 PTT」，取消则留在界面，确认才停发射 + 松键退出。
   - 未发射状态下关闭窗口**立即退出、无任何弹窗**（实测约 0 秒）。
3. **单实例锁**
   - `Program.cs` 用 `Local\SatControl_BH8QYZ_SingleInstance` 互斥体；重复启动会把已运行的主窗口提到前台再自行退出（实测第二个进程退出码 0，进程数恒为 1），避免两份程序抢同一个串口/声卡。
4. **关键路径不再静默失败**
   - `SaveSstvConfig`、`SaveVideoConfig`、`SaveConfig`、两处 `CloseSerial`、QSO 保存、`QsoLogStore.Load` 的 `catch` 全部改为记录 `SatControl.Log.Error/Warn`，写配置失败、串口关不掉、日志读损坏都会在 `%LOCALAPPDATA%\SatControl\logs\` 留痕。
5. **RTSP 重连改为指数退避**
   - 原来固定 5 秒一直重试；现为 1 → 2 → 4 → 8 → 15 秒封顶，出过帧则复位回 1 秒；状态行文案改为「RTSP 中断，N 秒后重连（已中断 X 秒）」。
   - 实测（把地址指向错误端口）：`退避 1s（0.0s）/ 2s（5.7s）/ 4s（12.3s）/ 8s（20.8s）/ 15s（33.4s）`；改回真实地址即刻握手出图。
6. **`sstv\incoming` 自动保洁**
   - 启动时执行一次：PNG 超过 500 张时只删「30 天以前」的最旧若干张，删到 400 张为止；`tx-debug.log` 超过 2 MB 直接删除。近期图片永不自动删。
   - 实测：造 551 张（其中 520 张 40 天前）+ 3 MB `tx-debug.log` → 启动后 PNG 剩 400 张、旧日志被删。

## 二、功能补齐

1. **ADIF 导出补全卫星通联必需字段**
   - 新增 `<BAND>`（按频率自动判波段：70cm / 2m / 23cm / 13cm / 6cm / 3cm / 6m / 10m / 40m）、卫星通联自动写 `<PROP_MODE:3>SAT`、新增本台网格 `<MY_GRIDSQUARE>`（6 位 Maidenhead，按站点经纬度换算）。
   - 实测：`BandOf(437.800)=70cm`、`145.990=2m`、`2400.5=13cm`、`10368=3cm`、`7.02=40m`；`ToGrid(27.54,106.83)=OL37jm`。
2. **过境预报可点击定位**
   - 单击某次过境：该行灰底选中，状态摘要显示「过境#N MM-dd HH:mm 峰值X° 时长X分」；双击：立即把云台指向这次过境的峰值方位/仰角（方位取升落方位的中点），由 250 ms 云台随动驱动追星；「模拟过境」也优先用选中的那一次。
3. **星历老化提示**
   - `Sgp4Tracker` 新增 `OldestTleDays`；过境预报卡标题栏右侧显示「星历 N 天」，超过 7 天转橙色并追加「建议更新」，提醒你刷新 TLE（当前实测显示「星历 5 天」）。
4. **电台面板 HOME 键落到实处**
   - 由占位改为「VFO-A 回当前下行频率并关 SPLIT」，状态栏回执「HOME：VFO-A 已回到 X MHz，SPLIT 关」。

## 三、打磨

1. **命名去 QSSTV 残留**：`QsstvListModes()` → `SstvModeList()`（V0.0.4 已自研解码，名字不再挂旧外部程序）。
2. **无障碍名**：电台设置里的型号、串口、波特率、接收频率、发射频率五个控件补 `AccessibleName`，读屏软件不再念成空。
3. **摄像头密码本地加密（Windows DPAPI）**
   - 新增 `Control/Secret.cs`，`CryptProtectData/CryptUnprotectData` + `CRYPTPROTECT_UI_FORBIDDEN`，落盘格式 `enc:<Base64>`，只能被同一 Windows 账户解开；旧明文值原样兼容，首次保存时自动转成密文。
   - 实测：设 `T3st#Pass2026` → 存盘 `密码=enc:AQAAANCM…` → 解密回 `T3st#Pass2026`；旧明文 `Xbc20180512` 可直读并被自动迁移为密文。公开包脱敏脚本仍按 `密码=` 键名清空，加密后照样能清掉。
4. **更新检查不再漏 pre-release**
   - 原来拉 `/releases/latest`（会跳过 prerelease，测试版永远查不到新版）；改为拉 `/releases?per_page=10` 取最大 `tag_name` 与本地版本逐段比较，更新时状态栏提示「新版 Vx」并写日志。
   - 实测日志：`[update] 已是最新：GitHub v0.0.8 / 本地 V0.0.8`。

## 四、验证方式

| 项目 | 取证方式 | 结果 |
| --- | --- | --- |
| 未发射时关闭 | 发 `WM_CLOSE` 计时 | 立即退出，无弹窗 |
| 单实例 | 连续启动两次 | 第二个退出码 0，进程数 1 |
| RTSP 退避 | 地址改错误端口跑 42 秒看日志 | 1/2/4/8/15 秒序列成立 |
| incoming 保洁 | 临时目录造 551 张 png + 3MB 日志 | 剩 400 张，日志删除 |
| ADIF | 独立小程序编译 `Control/QsoLog.cs` 实跑 | BAND/网格/PROP_MODE 全部正确 |
| DPAPI | UIA 改密码→点确定→读 ini→解密 | `enc:` 落盘且解密还原一致，旧明文兼容 |
| 更新检查 | 日志 `[update]` 行 | 已是最新 v0.0.8（本版为 v0.0.9 时同理） |
| 星历提示 / 过境点击 / 视频出图 | 全窗截图 | 「星历 5 天」、选中行灰底、画面 1280×720 |

**依赖电台的两项**（发射中关闭的确认框、HOME 键实际下发）需 991A/705 开机后实机复核，本版仅完成代码与逻辑验证。

## 五、工程与版本

- 版本号：窗口标题「测试版 V0.0.9」，程序集/文件版本 `0.0.9.0`。
- 新增源文件：`Control/Secret.cs`。
- 改动文件：`Program.cs`、`Form1.cs`、`Control/RadioCat.cs`、`Control/QsoLog.cs`、`Orbit/Sgp4Tracker.cs`、`Video/Auto/RtspVideoEngine.cs`、`README.md`、`release_notes_v0.0.9.md`。
- 未新增任何 NuGet 包，依赖仍是 OpenTK 4.0.2 / NAudio 2.2.1 / System.IO.Ports 8.0.0（全 MIT）。

## 六、本版未做

- 视频卡高度跟随画幅（16:9 塞进 1.44 卡片必然留白的方案），按你的要求先不改。
- 安卓端，按约定全部先不动。
- 全工程仍存量的空 `catch`（约 119 处）本轮只处理了高频失败的关键路径，其余留作后续清理。
