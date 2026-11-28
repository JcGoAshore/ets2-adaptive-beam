# 技术笔记：欧卡2 灯光内存结构与转向来源

目标是让大灯随方向盘转动。SCS 引擎本身没有这个功能，所以全部工作在运行时内存层面完成。
以下结论都在 ETS2 **1.62.3.3 (64-bit)** 上实测得到。

## 1. 引擎侧确认没有自适应大灯

从 `eurotrucks2.exe` 中取出大灯单位 `accessory_head_lights_data` 的全部属性名：

```
low_beam_left_rot / low_beam_right_rot / hi_beam_left_rot / hi_beam_right_rot
front_beam_* / roof_beam_* / front_roof_beam_*
*_range / *_angle / *_aspect / *_color(_specular/_ambient) / *_bias
*_refracted_* / *_mask / *_attenuation / *_sign_*
no_parking_light / reflectors_offset / reflectors_distance
```

`*_rot` 是生成卡车时读一次就烘进灯光的静态欧拉角，没有任何随转向更新的字段。
因此纯 `.sii` / `.scs` 数据 Mod 只能把灯"永久掰歪"，做不到随方向盘扫。

1.62 原厂真实数值（从游戏内存里的 def 原文取到）：

| 类型 | low range | low angle | low aspect |
|---|---|---|---|
| 标准卤素 | 80 | 65 | 2 |
| 氙气 / LED | 90 | 65 | 2 |

高光颜色形如 `hi_beam_color (10.236362, 11.114907, 13.000003)`，运行时按 ÷4 存放（2.559 / 2.779 / 3.25）。

## 2. 灯光记录在内存中的结构

扫描指纹：`(range, 65.0, 2.0)` 三个连续 float，`range ∈ [40, 400]`。

```
记录起点 = 命中地址 − 0x60
```

组内布局（每组 = 一种灯，间隔 0xB8）：

| 偏移 | 内容 |
|---|---|
| `+0x20` | 左灯欧拉角 (pitch, yaw, roll) |
| `+0x2C` | 右灯欧拉角 |
| `+0x38` | 高光色 (specular) |
| `+0x44` | 颜色 ÷ 4 |
| `+0x50` | 环境色 (ambient) |
| `+0x60` | range / angle / aspect |

每套 unit 含 5 组，顺序：近光、远光、前辅助、车顶射灯、前顶射灯。

改 `+0x24`（左灯 yaw）即可实时改变光束方向；实测掰 40° 后亮区质心偏移 −0.117，还原后完全恢复。
**注意必须"基准 + 偏移"地写**，直接 `当前值 += 偏移` 会逐帧累加。

## 3. 转向角来源

游戏插件目录里通常装有 `scs-telemetry.dll`，它把 SCS SDK 遥测写进共享内存 `SCSTelemetry`（最大 16KB）。

- 打开方式：`OpenFileMappingW(FILE_MAP_READ, "SCSTelemetry")` + `MapViewOfFile(16384)`
- 转向角偏移：**`0x3BC`**（`0x3CC` 有一份相同的副本）
- 类型 float，满舵 `±1.0`

验证方法：一边连续采样该偏移，一边打方向盘，可得到规整的 `+1.00 → 0 → −1.00` 序列。

这个来源与外设无关：键盘、方向盘、手柄都走同一条数据，因此插件不需要读任何输入设备。

## 4. 如何找到"玩家这辆车"的 unit

内存里同时存在 30+ 套 unit（玩家车 + 周围 AI 车）。地址每次启动都变，因此运行时自动标定：

1. 逐套 unit 把灯光 yaw 掰 40°，等 140ms，截屏计算路面区域亮度，再还原
2. 画面不稳定（驾驶中/过场）直接放弃整轮，避免误判
3. 每套用"掰之前/掰之后"两次采样取中点作为局部基准，抵消漂移
4. 只保留明显高于底噪（median）的最多 2 套 —— 实测玩家车 `delta≈10`，AI 车 `≈0.15`

标定成功后记住这几套 unit 的地址与各自 5 组的基准角度，逐帧写入 `基准 + 转向 × maxyaw`。

## 5. 已知的坑（踩过）

- **不要在 `DllMain` 里建工作线程**：游戏加载器锁未释放，易死锁/崩溃。
- **必须导出 `scs_telemetry_init`**，否则游戏会 `FreeLibrary` 卸载 DLL；此时若线程还在跑就会访问已卸载代码 → `0xC0000005`。
  插件里用 `GetModuleHandleEx(GET_MODULE_HANDLE_EX_FLAG_PIN)` 把模块钉死，杜绝这种情况。
- 扫描 2.6GB 私有内存时，`__try/__except` 只应套在"整段区间"外层，不要每个 float 套一次，否则慢一个数量级。
- 标定必须在**静止**状态：驾驶时亮度自然波动会把所有 unit 都判成"有效"。