# ETS2 Adaptive Beam · 欧卡2 夜间车灯随方向盘转动  `v1.2.0`

[English](README.en.md)

> 打方向时近光、远光、车顶射灯跟着转向扫，过弯能提前照亮弯内两侧。
> 以游戏插件形式工作（`bin/win_x64/plugins`），游戏启动自动加载，**无需管理员、无黑窗口**。

```
方向盘  →  SCSTelemetry 共享内存(转向角)  →  插件  →  改写灯光记录 yaw  →  光束转动
```

## v1.2.0 最大的变化：不用标定了

| | v1.1.0 | **v1.2.0** |
|---|---|---|
| 识别车灯 | 截屏比对（掰灯看画面） | **结构扫描内存** |
| 每次进游戏 | 必须标定一次 | **什么都不用做** |
| 白天/黑夜 | 白天常常失败 | **都行**（不依赖画面） |
| 性能 | 标定时会卡顿 | **零抓屏、零卡顿** |

实测：`1398 records -> 35 light runs`（13 亿条记录里筛出 35 组真实车灯）。

## 安装

1. 解压后运行 `panel\BeamOverlay.exe` 旁边的安装脚本，或手动：
2. 把 `plugin\ETS2AdaptiveBeam.dll` 和 `panel\BeamOverlay.exe` 复制到
   `...\Euro Truck Simulator 2\bin\win_x64\plugins\`
3. 启动游戏即可（插件会自动把面板静默拉起）

## 使用

| 操作 | 效果 |
|---|---|
| 进游戏 | 插件自动扫描车灯（约 3 秒），面板静默在后台 |
| 开车打方向 | 光束跟随（默认 22°） |
| **F6** | 呼出 / 隐藏设置面板 |
| 面板里改参数 | 1 秒内生效，不用重启 |
| 退出游戏 | 面板自动退出（不会卡住 Steam 状态） |

### 面板里能调什么

| 参数 | 范围 | 实际效果 |
|---|---|---|
| **偏转幅度** | 0~40° | 满舵时光束偏转多少，22° 是比较自然的量 |
| **平滑** | 0.05~1.0 | 越小越跟手，越大越柔和 |
| **启用随动** | 开/关 | 关掉会立刻把光束复位 |
| **重新扫描** | 按钮 | 换车/换存档后点一下重新找灯 |

## 已知限制（诚实版）

1. **AI 卡车的灯光束也会跟着转**：因为玩家的车和 AI 用的是同一批灯光记录，插件写入的是整批。
   夜里迎面看 AI 车可能看到它的光束摆动。
2. **独占全屏可能看不到面板**：面板是置顶窗口，建议用**无边框窗口化**。
3. **面板不接管键鼠**：面板打开时游戏仍可能响应 WASD（ReShade 那种完整接管没做）。
4. **只适配 ETS2 1.62.3.x (64-bit)**；游戏更新后内存布局变化会失效。
5. 联机（HaulMP 等）属于客户端改内存，**风险自负**。

## 热键

| 键 | 作用 |
|---|---|
| **F6** | 呼出 / 隐藏面板（可用 Esc 关闭） |

## 配置

`plugins\ETS2AdaptiveBeam.ini`（面板会自动改这个文件）：

```ini
[beam]
maxyaw=22.0      ; 偏转幅度
smooth=0.25      ; 平滑
enabled=1        ; 总开关
hotkey=119       ; F8 开关随动（旧热键仍可用）
recalhotkey=120  ; F9 重新扫描
lightlow=1630    ; 遥测里的近光状态字节(0x62E)，用于判断灯是否打开
steer_offset=956 ; 转向字段偏移(0x3BC)
```

## 原理

1. 欧卡 1.62 没有自适应大灯，`accessory_head_lights_data` 只有静态欧拉角。
2. 灯光记录布局：`+0x20` 左灯旋转、`+0x2C` 右灯旋转、`+0x60` range/angle/aspect。
3. 一组大灯 = 5 条记录，连续排列，组距 `0xB8`。
4. **v1.2.0 的识别方式**：按"range/angle/aspect 合法 + 旋转合法 + 连续 ≥3 组"扫描内存，
   得到 35 组真实车灯记录（与 NecroCX Light Panel 的 "35 headlights detected" 一致）。
5. 每帧写 `+0x2C`（yaw）= `基准 + 转向 × maxyaw × 平滑`，永不累加。

## 编译

```bat
build\build_plugin.bat     :: plugin\ETS2AdaptiveBeam.dll
build\build_panel.bat      :: panel\BeamPanel.exe (旧)
:: 新面板
csc /target:winexe /out:panel\BeamOverlay.exe src\BeamOverlayPanel.cs
```

## 排错

| 现象 | 处理 |
|---|---|
| 光束不动 | 看 `plugins\ETS2AdaptiveBeam.log` 有没有 `scan: N records -> M light runs`；M 为 0 说明没扫到 |
| 面板不出 | 确认 `BeamOverlay.exe` 在 plugins 目录；按 F6；独占全屏改为无边框窗口化 |
| Steam 显示一直在游戏中 | 已修（面板随游戏退出）；若仍出现，手动结束 `BeamOverlay.exe` |
| 换车后不跟随 | 面板点「重新扫描」或按 F9 |

## 后续计划

- 面板接管键鼠（ReShade 式）
- 只对玩家车辆生效（避免 AI 光束跟随）
- 色温 / 射程 / 扩散调节（对齐 NecroCX）
- 真正内嵌 UI（hook D3D11 `Present`）

## 许可

MIT，见 [LICENSE](LICENSE)。