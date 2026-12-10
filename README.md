# 迈杰中控（MaijieController）

Windows 桌面端中控控制程序。通过 USB 转串口连接迈杰一体机中控，负责连接、设备信息、卡号白名单、控制码、原始存储、事件 HUD 和自动化。

源码：[github.com/SHXZ-OSS/MaijieController](https://github.com/SHXZ-OSS/MaijieController)

## 功能

- 串口自动检测、握手、断线重连。
- 连接后读取基础信息：版本、MAC、服务器；卡号和控制码由各自页面按需读取。
- 卡号白名单：读取、刷卡采集、写入、版本管理，最多 3840 张。
- 控制码：新版 50 字节块 / 旧版 64 字节槽，支持映射表和录播码。
- 开发者模式：原始存储读写、原始帧发送、完整帧日志。
- 事件：关机/延时关机、白板 USB、刷卡、摄像头 2A、学生桌、教师无线麦。
- 事件管线：日志 → HUD → 自动化 → UI；HUD 只显示收到的事件和连接状态。
- 自动化：统一列表，内置规则只能启停，自定义规则可运行命令或发送串口帧（需开发者模式）。
- 托盘常驻，关闭窗口静默隐藏；设置自动保存。
- 原生 WinUI 3 + Mica，管理员权限运行；开机自启使用最高权限计划任务，不弹 UAC。

## 界面

| 控制台 | 自动化 |
| --- | --- |
| ![控制台](docs/screenshots/dashboard.png) | ![自动化](docs/screenshots/automation.png) |

| 卡号 | 设置 |
| --- | --- |
| ![卡号](docs/screenshots/cards.png) | ![设置](docs/screenshots/settings.png) |

## 技术栈

- .NET 11 / C#，`net11.0-windows10.0.19041.0`
- WinUI 3，Windows App SDK 2.7
- CommunityToolkit.WinUI.Controls.SettingsControls
- System.IO.Ports
- Inno Setup 6

## 代码结构

```text
Configuration/       应用配置
Core/Protocol/       帧构造、解析、校验
Core/Engine/         串口生命周期、存储事务、电源、信息读取
Core/Events/         事件解析与统一管线
Features/Automation/ 自动化规则与执行
Features/Whiteboard/ HID 触摸屏启停（SetupAPI）
Pages/               控制台、自动化、卡号、设置及开发者页面
Services/            HUD、托盘、对话框、Win32
installer/           Inno Setup 安装脚本
docs/                协议文档
```

## 构建

需要 .NET 11 SDK 和 Windows 11。项目使用 x64、框架依赖发布（目标机需安装 .NET 11 运行时）。

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish/MaijieController
```

发布目标会把 WinUI 的 `.xbf` 和 `MaijieController.pri` 一起带进发布目录，缺少它们会在创建主窗口时崩溃。

安装器：

```powershell
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\MaijieController.iss
```

输出到 `dist\MaijieController-Setup-1.0.0.exe`。安装器会安装到 `C:\Program Files\MaijieController`，创建开始菜单快捷方式，卸载时删除自启计划任务。

## 运行

- 程序在清单里声明 `requireAdministrator`，手动启动会请求管理员权限。
- 设置里打开“开机自启”后，会创建登录计划任务 `MaijieController`（最高权限），登录时管理员启动且不弹 UAC。
- 配置和日志在 `%APPDATA%\MaijieController`。

## 协议

串口协议、帧格式、存储映射和事件表见 [docs/PROTOCOL.md](docs/PROTOCOL.md)。

## 许可

[MIT](LICENSE)
