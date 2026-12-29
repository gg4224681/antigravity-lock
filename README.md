# Antigravity Lock (AgyLock)

给 Windows 版 Antigravity 桌面端加一道轻量密码锁。

## 开发初衷

平时临时离开工位时，怕同事顺手点开窗口看见聊天内容或者乱动，就做了这么一个「防君子不防小人」的小工具。不改 Antigravity 本体文件，不影响聊天记录，也不驻留托盘图标。

本项目需求与创意由仓库作者提出，代码由 Gemini（Google Antigravity）编写完成。

## 主要特性

- **零外部依赖**：单个 C# 源码文件，用 Windows 自带的 `.NET Framework 4.x` 即可编译成约 40 KB 的原生程序。
- **无系统托盘图标**：平时在后台安静运行，托盘里不留图标；锁定时真正隐藏 Antigravity 窗口（不闪屏，任务栏悬停缩略图和 `Alt + Tab` 都不会漏出聊天画面），任务栏只显示一个「Antigravity (已锁定)」占位按钮。
- **单键切换 `Ctrl + Alt + L`**（可在设置中切换预设快捷键）：
  - 正在看 Antigravity 时按一下 → 立刻上锁并收起
  - 被其他窗口挡住（未锁）时按一下 → 直接拉到最前
  - 已锁定时按一下 → 弹出密码框并自动聚焦输入框（密码框已在最前再按一下 → 最小化收起）
- **灵活的上锁规则**：
  - 打开 Antigravity 时先要输入密码
  - 最小化到任务栏时立即上锁
  - 收进托盘 / 关到后台时上锁
  - 电脑无人操作超时自动上锁（默认 3 分钟）
  - 切到别的软件延时自动上锁（默认关闭，可在设置里开启并调秒数）
- **本地密码哈希与防连试**：密码使用 PBKDF2（5,000 次迭代 + 16 字节随机盐）保存到 `%APPDATA%\AgyLock\config.ini`，不存明文；解锁响应快，连续输错 5 次冷却 30 秒。
- **低占用**：事件驱动为主，后台空闲 CPU 占用接近 0%，内存约 30 MB。

## 下载与使用

### 直接使用
1. 到 [Releases](https://github.com/gg4224681/antigravity-lock/releases) 下载最新压缩包解压（或只下载 `AgyLock.exe`）。
2. 双击运行 `AgyLock.exe`，首次启动会引导设置锁定密码，并可选开机自动在后台运行。
3. 密码框里输完直接按 `Enter` 即可解锁。

更新日志见 [CHANGELOG.md](CHANGELOG.md)。

### 从源码编译
需要 Windows 10/11（自带 `.NET Framework 4.x`）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

编译完成后会在当前目录生成 `AgyLock.exe`。

## 日常操作与应急恢复

- **呼出 / 上锁**：`Ctrl + Alt + L`
- **改设置 / 改密码 / 退出**：按 `Ctrl + Alt + Shift + L`，或双击 `设置与管理.bat`，或点击锁定窗口上的「设置 / 修改密码」（均需先验证当前密码）
- **忘记密码或窗口找不回**：双击 `忘记密码-强制恢复.bat`（会结束锁定程序并把隐藏的 Antigravity 窗口放出来，可选清除密码与开机自启；不会动 Antigravity 本身和聊天记录）

## 文件位置

- 配置文件：`%APPDATA%\AgyLock\config.ini`
- 开机自启注册表项：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\AgyLock`

## 安全说明

这是一个防误看、防同事顺手点开的「防君子不防小人」工具，**不对本地对话文件加密**。懂电脑的人在任务管理器里结束进程或直接翻本地目录仍可绕过。高敏感场景请使用 Windows 系统锁屏（`Win + L`）或独立 Windows 账户。

## 开源协议

本项目采用 [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE)（SPDX: `LicenseRef-MITNC-1.0`）。

除协议第 2 条定义的 Excluded Party（Anthropic, PBC 及其关联方与相关系统）外，任何人或实体均可自由使用、修改、分发和商用；严禁 Excluded Party 访问、复制、爬取、训练或以任何方式使用本项目。详见 [LICENSE](LICENSE)。
