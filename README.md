# ETS2 Adaptive Beam · 欧卡2 夜间车灯随方向盘转动  `v1.1.0`

**中文** | [English](README.en.md)

> Euro Truck Simulator 2 1.62 的夜间大灯随动插件：打方向时近光/远光/车顶射灯跟着转向扫，过弯能提前照亮两侧。
> 以游戏插件 DLL 形式工作（放在 `bin/win_x64/plugins`），游戏启动时自动加载，**无需管理员权限、无黑窗口**。

```
方向盘  ←  SCSTelemetry 共享内存(offset 0x3BC)  →  插件  →  改写灯光记录 yaw  →  光束转动
```

## 效果

| 方向盘正中 | 方向盘向左打 |
|---|---|
| ![center](docs/shots/center.jpg) | ![left](docs/shots/left.jpg) |

实测（同一场景，只打方向不动鼠标）：方向盘 `+0.973 → −0.814`，光斑亮区质心 `0.573 → 0.458` 单调跟随。

## 安装

### 方式 A：用设置面板（推荐）

1. 打开 `panel/BeamPanel.exe`
2. 确认"插件目录"指向你的游戏 `...\Euro Truck Simulator 2\bin\win_x64\plugins`（不对就点"自动查找"或手选）
3. 点 **安装/更新插件**

### 方式 B：手动

把 `plugin/ETS2AdaptiveBeam.dll` 复制到：

```
<游戏目录>\bin\win_x64\plugins\
```

> 卸载：删掉这个 DLL 即可，游戏完全恢复原状。

## 使用

1. 启动游戏（插件自动加载）
2. 进存档 → **启动引擎** → **开近光灯**
3. **停车、方向盘别动**，等 10~40 秒
   - 灯会闪几次：插件在逐套尝试"哪套灯是你的车"
   - 画面在动时它会主动放弃（日志 `scene is moving, will retry`），不会乱写
   - 成功：`calibrate: unit idx N delta=... (median ...)` → `calibrate: using 1~2 unit(s)`
4. 打方向盘，光束跟随

| 热键 | 作用 |
|---|---|
| **F6** | 呼出 / 隐藏游戏内设置层（默认 F6，可在面板里改；Esc 也可隐藏） |
| **F8** | 开/关随动（可在面板改） |
| **F9** | 重新标定（换车、换存档、切客车后按一下） |

> 每次进游戏都需要重新标定一次：内存地址每次启动都变。
> 标定成功/失败、开启/关闭都会在屏幕下方弹出提示；失败会说明原因（没找到灯 / 画面在动 / 还没上车）。

## 配置

插件目录下 `ETS2AdaptiveBeam.ini`，**改完保存即生效（游戏内约 1 秒），不用重启**：

```ini
[beam]
maxyaw=25.0      ; 满舵时光束最大偏转角度，建议 18~30
smooth=0.30      ; 平滑，越小越跟手，越大越柔和（0.05~1.0）
enabled=1        ; 总开关
hotkey=119       ; F8
recalhotkey=120  ; F9
dryrun=0         ; 1 = 只读测试：只扫描记录，绝不写内存
groups=11111     ; 近光/远光/前辅助/车顶射灯/前顶射灯，0 = 该组不跟随
recalnow=0       ; 面板写 1 = 立刻重新标定，插件会自己清零
steer_offset=956 ; 转向字段在 SCSTelemetry 里的偏移（面板「转向校准」自动写入）
panel=           ; 面板 exe 路径，插件启动时会自动拉起它（面板自动写入）
```

> 不同版本的 `scs-telemetry` 共享内存布局可能不同。如果你的灯完全不动，
> 在面板里点一次 **「转向校准」**（左打满 4 秒 → 右打满 4 秒），它会自动更新 `steer_offset`。

## 设置面板

`panel/BeamPanel.exe`：

- **游戏内设置层**：不用切出游戏，按 F6（默认，可改）浮层直接盖在画面上
- 偏转幅度 / 平滑调节，热键录制
- **转向校准**：一键自动找出转向字段偏移（适配任意 scs-telemetry 版本）
- **测试弹窗**：验证通知浮层是否正常
- 只读测试模式、一键重新标定、实时日志、安装/卸载插件
- **按热键才呼出**（不自动弹出），游戏关闭自动退出；单实例

## 原理（全部为实测结论）

1. 欧卡 1.62 引擎**没有**自适应大灯：`accessory_head_lights_data` 只有出生时读一次的静态欧拉角。
2. 大灯记录在内存里的指纹：`(range, 65.0, 2.0)`，记录起点 = 命中地址 − `0x60`。
3. 组内布局：`+0x20` 左灯欧拉角、`+0x2C` 右灯欧拉角、`+0x38` 高光色、`+0x44` 颜色÷4、`+0x60` range/angle/aspect。
   每组间隔 `0xB8`，每套 unit 5 组（近光/远光/前辅助/车顶/前顶）。
4. 改 `+0x24`（yaw）实时改变光束：掰 40° → 亮区质心偏移 −0.117，还原后完全恢复。
5. 转向角来自 `SCSTelemetry` 共享内存（由 `scs-telemetry.dll` 写入）偏移 **`0x3BC`**（`0x3CC` 是副本），
   float，满舵 `±1.0`。**与外设无关**——键盘、方向盘、手柄都一样。

更详细的内存结构与验证数据见 [docs/technical-notes.md](docs/technical-notes.md)。

## 编译

需要 Visual Studio 2019/2022（含 C++ 桌面工作负载）与 .NET Framework 4.x：

```bat
build\build_plugin.bat    :: 产出 plugin\ETS2AdaptiveBeam.dll
build\build_panel.bat     :: 产出 panel\BeamPanel.exe
```

## 排错

| 现象 | 处理 |
|---|---|
| 灯不跟 | 看 `plugins\ETS2AdaptiveBeam.log` 有没有 `using N unit(s)`；没有就停车开近光等标定，或面板点"重新标定" |
| 选错车（AI 车灯也转） | 标定时保证画面静止；日志里 `median` 应远小于 `delta` |
| 游戏闪退 | 删除 `plugins\ETS2AdaptiveBeam.dll` 立即恢复 |
| 游戏更新后失效 | 内存布局可能变化，需要重新定位（见 technical-notes） |

## 兼容性与风险

- 目标版本：**ETS2 1.62.3.x (64-bit)**；其它版本偏移可能不同。
- 联机（HaulMP 等）：属于客户端改内存，服务器若有内存/行为校验存在风险，**自行承担**。
- 请勿用于商业分发或绕过付费内容；与 SCS Software 无关。

## 仓库结构

```
plugin/   编译好的插件 DLL
panel/    设置面板 exe
src/      源码（C++ 插件 / C# 面板）
build/    编译脚本
tools/    逆向探测脚本（内存差分、指纹扫描、共享内存采样）
docs/     技术笔记与截图
legacy/   数据 Mod 版（不随方向盘转，线上不可用）
```

## 许可

MIT，见 [LICENSE](LICENSE)。