# tools

逆向分析用的辅助脚本，均为可选工具（插件本身不需要它们）。

| 脚本 | 作用 |
|---|---|
| `imgdiff.py a.png b.png [diff.png]` | 比较两张截图：路面区域亮度、亮区质量、亮区质心位移 |
| `centroid.py a.png b.png ...` | 批量输出亮度/质心，用来判断光束是否随转向移动 |
| `shmdump.ps1 -Out out.bin -Bytes 4096` | 把 `SCSTelemetry` 共享内存 dump 到文件，便于找字段 |

典型用法：

`at
python tools\imgdiff.py before.png after.png
python tools\centroid.py shots\*.png
powershell -ExecutionPolicy Bypass -File tools\shmdump.ps1 -Out shm.bin -Bytes 16384
`

转向角字段（`0x3BC`）就是用 `shmdump.ps1` 连续采样、同时打方向盘比对出来的。
