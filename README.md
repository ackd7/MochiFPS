# MochiFPS

一款轻量级 Windows 游戏帧率、硬件功耗与温度监控软件（类似 MSI Afterburner 与游戏加加），界面设计参考 [feice11/mochi-compose](https://github.com/feice11/mochi-compose)（G2 连续圆角、Liquid Glass 磨砂玻璃高光与弹簧动效）和 [compose-miuix-ui/miuix](https://github.com/compose-miuix-ui/miuix)（HyperOS 胶囊导航、分组卡片与触感开关）。

## 核心功能

- **零注入反作弊友好帧率检测**：基于 Windows ETW (`Microsoft-Windows-DXGI`、`Microsoft-Windows-D3D9`、`Microsoft-Windows-DxgKrnl`) 实时捕获帧率、1% Low 帧率与帧时间波形，不注入游戏 DLL。
- **硬件温度与功耗监控**：集成 `LibreHardwareMonitorLib`，实时展示 CPU、GPU、内存及主板/硬盘等全部温度与功耗传感器数据。
- **Liquid Glass 游戏悬浮窗 (OSD)**：置顶、鼠标穿透、不抢占焦点，支持解锁自由拖动、预设四角位置、调节透明度与缩放、自由开关各项指标。
- **极低后台资源占用**：支持最小化到系统托盘；隐藏主界面且无游戏运行时自动暂停空闲传感器轮询。
- **自定义进程黑名单**：内置常见浏览器、聊天工具、编辑器等默认黑名单，支持手动输入或从“当前运行进程”列表中一键屏蔽非游戏软件。
- **游戏结束性能与功耗报告**：游戏退出后自动弹出总结报告窗口，展示平均/最低/最高/1% Low 帧率、CPU/GPU 平均与峰值功耗及温度、估算耗电量 (Wh)，并提供交互式 FPS / 功耗 / 温度曲线图，同时保存历史记录。
- **开机延迟自启动**：通过 Windows 计划任务 (`Task Scheduler`) 原生配置 `LogonTrigger` + `<Delay>PT{n}S</Delay>`，支持自由设置开机后延迟多少秒（0–600 秒）再启动，延迟期间零资源占用且免 UAC 弹窗。

## 下载与构建

本项目使用 GitHub Actions (`windows-latest`) 自动编译为 `.NET 8` 独立单文件可执行程序并发布至 **Releases**，无需安装 .NET 运行时，解压即用。
