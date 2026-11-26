# MochiFPS

一款轻量级 Windows 游戏帧率、硬件功耗与温度监控软件（仿照 MSI Afterburner / RTSS 游戏内 OSD 体验），界面设计参考 [feice11/mochi-compose](https://github.com/feice11/mochi-compose)（G2 连续圆角、Liquid Glass 磨砂玻璃高光与 iOS 26 弹簧动效）和 [compose-miuix-ui/miuix](https://github.com/compose-miuix-ui/miuix)（HyperOS 胶囊导航、分组卡片、分段控件与触感开关）。

## 核心功能

- **零注入反作弊友好帧率检测**：基于 Windows ETW (`Microsoft-Windows-DXGI`、`Microsoft-Windows-D3D9`、`Microsoft-Windows-DxgKrnl`) 实时捕获帧率、1% Low 帧率与帧时间波形，不注入游戏 DLL。
- **仿 MSI Afterburner 动态跟随游戏窗口 OSD**：
  - 自动追踪活跃游戏窗口客户区坐标（支持多屏与高 DPI 缩放），不再固定死在屏幕角落，拖动或缩放游戏窗口时 OSD 始终紧贴游戏画面。
  - 游戏最小化或 Alt+Tab 切出前台时自动隐藏，切回游戏立即恢复。
  - 内置三种视觉风格：**毛玻璃微星风 (Afterburner Glass)**、**经典透明微星风 (RTSS)**、**紧凑胶囊条 (Compact)**，并在设置页提供实时交互预览。
  - 支持展示 FPS、1% Low、帧时间、帧时间波形图、GPU 温度/占用/功耗/核心频率、显存 (VRAM)、CPU 温度/占用/功耗、系统内存 (RAM)，解锁拖动后自动记忆相对于游戏窗口左上角的偏移。
- **历史游戏数据分析中心**：
  - 汇总累计游玩场次、监控时长、历史平均帧率与估算耗电量 (Wh/kWh)。
  - 支持按游戏名搜索、按时间/帧率/时长排序，右侧内嵌交互式详情面板与帧率/功耗/温度曲线图，支持导出 CSV 与弹出独立报告窗口。
- **硬件温度与功耗监控**：集成 `LibreHardwareMonitorLib`，实时展示 CPU、GPU、内存及主板/硬盘等全部温度与功耗传感器数据，并支持实时功耗/温度曲线切换。
- **极低后台资源占用**：支持最小化到系统托盘；隐藏主界面且无游戏运行时自动暂停空闲传感器轮询与窗口追踪计时器。
- **自定义进程黑名单**：内置常见浏览器、聊天工具、编辑器等默认黑名单，支持手动输入或从“当前运行进程”列表中一键屏蔽非游戏软件。
- **开机延迟自启动**：通过 Windows 计划任务 (`Task Scheduler`) 原生配置 `LogonTrigger` + `<Delay>PT{n}S</Delay>`，支持自由设置开机后延迟多少秒（0–600 秒）再启动，延迟期间零资源占用且免 UAC 弹窗。

## 下载与构建

本项目使用 `.NET 8` WPF 构建，支持在 Windows 上直接编译运行，或通过 GitHub Actions (`windows-latest`) 自动发布为单文件可执行程序。
