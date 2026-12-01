# 小米电竞鼠标 2 · 任务栏电量显示（Mi Gaming Mouse 2 Battery Tray）

[![Release](https://img.shields.io/github/v/release/YYgtes/xiaomi-gaming-mouse-2-battery-tray?color=orange)](https://github.com/YYgtes/xiaomi-gaming-mouse-2-battery-tray/releases/latest)
![platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue)
![license](https://img.shields.io/github/license/YYgtes/xiaomi-gaming-mouse-2-battery-tray)

在 Windows 任务栏托盘区实时显示 **小米电竞鼠标 2（Mi Gaming Mouse 2）** 的剩余电量。

托盘图标是一个彩色小方块，里面的数字就是电量百分比；鼠标悬停或左键单击可查看电量、充电状态和电池温度。

## 适配型号

| 项目 | 参数 |
| --- | --- |
| 产品名称 | **小米电竞鼠标 2**（Mi Gaming Mouse 2） |
| 接收器设备名 | `Mi Gaming Mouse 2 Receiver` |
| USB 厂商 / 产品 ID | `VID_2717`（Xiaomi）/ `PID_5111` |
| 接口 | USB HID 复合设备，厂商自定义集合 `Usage Page 0xFFEF` |
| 连接方式 | 2.4G 接收器 / USB 有线 —— **仅这两种**，蓝牙直连模式读不到 |
| 通信协议 | Feature Report 64 字节，**Report ID = 5**，命令 `0x10` 读序列号、`0x16` 读电量 |

> 只要接收器的 `VID` 是 `2717` 且存在 `0xFFEF` 私有接口（64 字节 Feature Report），同系列小米键鼠大概率也能用，欢迎提 issue 反馈结果。

> 蓝牙直连模式下接收器读不到电量（那种情况下可看 Windows「设置 → 蓝牙和其他设备」里的系统电量）。

## 功能

- 托盘数字图标显示电量，颜色区分档位：绿 ≥50% / 橙 20–49% / 红 <20% / 蓝 充电中 / 灰 `?` 读不到
- 悬停、左键单击查看详情：电量、是否充电、电池温度
- 每 30 秒自动刷新，右键菜单可手动刷新
- **插拔接收器、开关鼠标时立即刷新**（监听 HID 设备热插拔，不用干等下一轮轮询）
- **电量低于 20% 弹一次气泡提醒**，充满或回到 25% 以上自动重置，不会反复骚扰
- **状态提示分得清**：没插接收器 / 鼠标关机休眠，两种提示不一样
- 命令行模式：`--once` 输出当前电量、`--debug` 打印原始 HID 报文，方便脚本调用和适配其它型号
- 可选「开机自动启动」（写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，删掉该值即取消）
- 单实例运行，不占任务栏位置、不弹窗、不联网、不上传任何数据
- **只读取电量**，不会改动 DPI、回报率、灯效等任何鼠标设置

## 下载

到 [**Releases**](https://github.com/YYgtes/xiaomi-gaming-mouse-2-battery-tray/releases/latest) 下载 `小米鼠标电量.exe`（单文件约 14 KB，双击即用，无需安装、无需管理员权限）。

也可以直接用仓库里的 [`dist/小米鼠标电量.exe`](dist/小米鼠标电量.exe)。

## 使用

1. 直接运行 `dist/小米鼠标电量.exe`（双击即可，无安装过程）。
2. 右键托盘图标：`刷新电量` / `开机自动启动` / `退出`。
3. 若任务栏看不到图标：Windows 11 默认把新程序的托盘图标收进「隐藏的图标」——点任务栏右下角 `∧` 把它拖出来，或到 `设置 → 个性化 → 任务栏 → 其他系统托盘图标` 打开。

## 命令行

```powershell
# 读一次电量，输出百分比（读不到输出 -1，退出码 1）
$v = .\小米鼠标电量.exe --once | Out-String

# 打印原始 HID 报告，适配其它型号 / 排查问题时用
.\小米鼠标电量.exe --debug

# 查看帮助
.\小米鼠标电量.exe --help
```

> PowerShell 对 GUI 程序默认不等待，所以管道 `| Out-String` 或 `Start-Process -Wait` 才能拿到结果；在 cmd / bat 里直接调用会自动等待。

`--once` 输出格式就是纯数字（如 `44`），可以直接被 Rainmeter、TrafficMonitor、状态栏脚本读取。

## 原理：小米电竞鼠标 2 接收器的 HID 协议

工具不依赖官方驱动，直接通过 USB HID 私有协议向接收器查询电量。协议与小米键鼠网页版驱动（<https://d.mihub.fun>）使用的 WebHID 协议一致：

- 接口：厂商自定义集合，`Usage Page = 0xFFEF`，`Feature Report` 长度 64 字节，**Report ID = 5**
- 发送格式（`HidD_SetFeature`，64 字节）：

  | 偏移 | 含义 |
  | --- | --- |
  | 0 | Report ID，固定 `0x05` |
  | 1 | 设备索引（本型号鼠标为 `1`，部分型号为 `0`） |
  | 2 | 命令字 |

- 命令字：

  | 命令 | 作用 | 返回内容 |
  | --- | --- | --- |
  | `0x10` | 读序列号 | byte3 = 长度 `0x14`，byte4..23 = 20 字节 ASCII 序列号 |
  | `0x16` | 读电池 | byte3 = 长度 `0x03`，byte4 = 状态，byte5 = 电量(0–100)，byte6 = 温度(℃) |

- 状态字节：`0x01` 正常、`0x02` 充电中；`0x30`（48）表示该索引上没有设备。

读取流程：`SetFeature(0x16)` → 等待约 90 ms → `GetFeature(Report ID 5)` → 校验 `byte2 == 0x16` 且状态合法，再取 `byte5` 作为电量。

## 编译

无需 Visual Studio，用系统自带的 .NET Framework 编译器即可（Win10/11 均自带）：

```cmd
build.cmd
```

或手动执行：

```cmd
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /codepage:65001 ^
  /out:小米鼠标电量.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\MiMouseBattery.cs
```

## 已知限制

- 仅支持 2.4G 接收器 / 有线模式；蓝牙模式下读不到（见上）。
- 与网页版驱动（d.mihub.fun）同时连接设备会抢占同一个 HID 接口，二者不要同时用。
- 鼠标休眠时可能返回无效状态，程序会显示上一次读数并标注「鼠标可能已休眠」。

## 许可证

[MIT](LICENSE)

## 更新记录

### v1.0.2（2026-12-01）

- 新增 **设备热插拔监听**（`WM_DEVICECHANGE` + `RegisterDeviceNotification`）：插拔接收器、开关鼠标立刻刷新，不再等 30 秒轮询
- 新增 **低电量提醒**：低于 20% 弹一次气泡；充电中或回到 25% 以上自动重置
- 状态提示细化：区分「没检测到接收器」与「鼠标无响应（关机/休眠）」，图标灰显逻辑也分开了
- 新增命令行 `--once`（输出电量数字）、`--debug`（打印 64 字节原始报告）、`--help`
- 修复：GUI 子系统的标准输出在重定向时按 UTF-8 输出，管道里读中文不再乱码

### v1.0.1（2026-12-01）

- 首个发布版本，适配 **小米电竞鼠标 2**（Mi Gaming Mouse 2，`VID_2717`/`PID_5111`）
- 托盘数字图标显示电量，按电量着色（绿 ≥50% / 橙 20–49% / 红 <20% / 蓝 充电中）
- 悬停 / 左键单击查看电量、充电状态、电池温度
- 右键菜单：刷新电量、开机自动启动、关于、退出
- 每 30 秒自动刷新；单实例；不联网；只读电量，不改鼠标任何设置
