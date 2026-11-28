# Changelog

## v1.0.0 (2026-11-28)

首个可用版本。

**插件（`plugin/ETS2AdaptiveBeam.dll`）**
- 作为正规 SCS 插件加载（导出 `scs_telemetry_init` / `scs_telemetry_shutdown`）
- 用 `GetModuleHandleEx(PIN)` 钉死模块，杜绝"线程存活但代码被卸载"导致的崩溃
- 从 `SCSTelemetry` 共享内存 offset `0x3BC` 读取转向角（与外设无关）
- 按单元自动标定玩家的车灯（截屏亮度差 + 稳定性检查 + 底噪抑制）
- 逐帧写 `基准角度 + 转向 × maxyaw`，同时作用于 5 组灯（近光/远光/前辅助/车顶/前顶）
- 配置热重载（改 ini 约 1 秒生效）、F8 开关、F9 重标定、只读测试模式、按组开关

**面板（`panel/BeamPanel.exe`）**
- 偏转幅度/平滑调节、热键录制、只读测试、一键重新标定、实时日志、安装/卸载插件

**其它**
- `legacy/AdaptiveBeamUI.exe`：独立的截屏定位版（需管理员）
- `legacy/NightBeamWide.scs`：纯数据 Mod，只加宽近光（不随动，线上不可用）
- `tools/`：逆向探测脚本（内存差分、指纹扫描、共享内存采样、截图比对）

### 验证

- 标定：`175 groups, 35 units` → `unit idx 15 delta=10.20 (median 0.15)` → `using 1 unit(s)`
- 转向角 `+0.973 → −0.814` 期间，亮区质心 `0.5728 → 0.4583` 单调跟随
- 玩家肉眼确认效果成立