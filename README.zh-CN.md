<div align="center">

<img src="docs/assets/icon.png" alt="HWND-Marimba Icon" width="88" height="88" />

# HWND-Marimba · 桌面窗口交响仪

**把你的 Windows 11 桌面窗口，变成可实时拖拽弯音的毛玻璃共鸣琴砖与光弦棱镜。**

[English](README.md) &nbsp;·&nbsp; **简体中文**

<br />

![Windows 11](https://img.shields.io/badge/Platform-Windows%2011-0A84FF?style=flat-square&logo=windows11&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10.0%20Native-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![CI](https://img.shields.io/github/actions/workflow/status/feedseawave/hwnd-marimba/ci.yml?style=flat-square&label=CI)
![Release](https://img.shields.io/github/v/release/feedseawave/hwnd-marimba?style=flat-square&color=E2A857)
![License: MIT](https://img.shields.io/badge/License-MIT-34C759?style=flat-square)

<br />

<img src="docs/assets/demo.gif" alt="HWND-Marimba Demo" width="840" />

</div>

---

一个纯原生 **C# / .NET 10 + Win32** 桌面声光物理乐器——零浏览器外壳、零外部音频采样包、全实时物理合成。它会轻盈地浮现在你的真实 Windows 11 桌面上，将任意非最大化的软件窗口（资源管理器、终端、浏览器、VS Code 等）以及自带的无边框 **DWM Acrylic 毛玻璃音砖**，变成可实时拖拽弯音的共鸣琴键与光学棱镜。

## 画面一览

| 毛玻璃音砖瀑布 & 悬停底栏 | 拖边实时弯音 & 渐隐游标尺 |
| :---: | :---: |
| ![毛玻璃音砖瀑布](docs/assets/waterfall.jpg) | ![拖边实时弯音](docs/assets/pitch-bend.jpg) |
| **灵动岛控制中心 & 双窗极光共鸣** | **光弦棱镜反射 & 色散星芒** |
| ![灵动控台与双窗共鸣](docs/assets/control-center.jpg) | ![光弦折射棱镜](docs/assets/laser-prism.jpg) |

## 快速开始

### 方式一：直接下载单文件 `.exe`（推荐，无需安装 .NET SDK）

前往 [GitHub Releases 最新版本](https://github.com/feedseawave/hwnd-marimba/releases/latest) 下载 **`HwndMarimba-win-x64.exe`**，在 Windows 11 上双击即可运行（自包含单文件可执行程序，零外部依赖）。

### 方式二：从源码编译运行

- **环境要求**：Windows 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download)（首次运行自动编译 Release 可执行文件）
- **启动方式**：克隆仓库后直接双击 [`run.cmd`](run.cmd)，或在终端执行：

```powershell
git clone https://github.com/feedseawave/hwnd-marimba.git
cd hwnd-marimba
.\run.cmd
```

## 核心玩法

1. **顶部灵动岛与控制中心**
   - 默认收起为极简黑曜石毛玻璃胶囊：动态 4 柱波形（悬停点击暂停/恢复）、阶梯召唤图标、**`音珠` / `光弦`** 滑动分段切换、当前调式、`···` 展开控制中心与 `×` 退出。
   - 点击 **`···`** 弹簧展开为控制中心，支持 4 套舞台编排（**瀑布 / 风铃 / 共鸣腔 / 棱镜**）、控制中心风格粗滑块（**音量 / 空间混响 / 音珠流速或光束角度**）、根音与 7 种调式、**顶边琴键 / 单音琴砖**、底板低音与一键录制 WAV。
2. **拖拽窗口边弯音 & 顶边琴键**
   - 窗口的**真实像素宽度**决定基准音高（越窄越高，越宽越低）。默认开启 **顶边琴键**，每扇窗口顶边按宽度切分为 2–8 个从左到右递增的调内音键，落点不同即可奏出完整旋律。
   - 拖拽窗口左右边缘时，音高实时连续滑动，顶部展开极简游标尺与侧边音高浮标；松手后自动吸附到当前调式音阶。
3. **无边框 Acrylic 毛玻璃音砖**
   - 点击灵动岛阶梯图标即可召唤原生 Windows 11 实时毛玻璃音砖（静置时仅保留居中音名与微弱高光边缘，鼠标悬停才淡入底部控制胶囊与右上角关闭钮）。
   - 支持直接点击窗体试音、拖拽任意位置移动、拖拽四边或四角实时缩放弯音、锁定音高、静音（作为无声弹性挡板/反射镜）以及切换 **6 种内置音乐厅声学音色**：

| 音色 | 声学特征 |
| :--- | :--- |
| **温润木琴** | 柔软毛毡槌敲击木琴基频与温和泛音 |
| **毛毡钢琴** | 柔和槌击与轻微非谐波温润共鸣 |
| **颤音琴** | 金属琴片搭配 5.0 Hz 马达柔颤音 |
| **玻璃琴** | 空灵泛音与长尾延音共鸣 |
| **丝绒低音** | 沉稳饱满的次低八度共鸣底声 |
| **钢片琴** | 清澈通透的高八度晶莹铃音 |

4. **桌面玻璃环发射点**：半透明圆环即发射点（最多添加到 **4 个**）——左键拖拽移动、鼠标滚轮调角、左键单击立即发射、右键打开菜单。
5. **双窗共鸣腔**：将任意两扇窗口推近（间距约 15–160 px），中间会泛起柔和的极光驻波；音珠落入后往返蓄能升调，蓄满绽放 `add9 / maj9 / min9` 和弦共鸣琶音。
6. **光弦折射模式**：切换至 **`光弦`** 后，带细微暖冷色散的柔光束会在各扇窗口边缘间最多镜面反射 10 次，光子沿光路依次触发音符（支持开启摆扫或锁定角度循环乐句）。
7. **立体声 WAV 录制**：展开控制中心点击 **`录制`**，即可将 44.1 kHz 16-bit 立体声实时演出保存至 `recordings\` 目录。

## 全局快捷键

| 快捷键 | 功能 |
| :--- | :--- |
| `F6` | 静音 / 取消静音（平滑淡入淡出） |
| `F7` | 所有发射点立即发射一波 |
| `F8` | 暂停 / 恢复演奏 |
| `F9` 或 `Ctrl+Shift+Q` | 立即退出并自动关闭召唤的玻璃音砖 |

展开控制中心点击 **`托盘`** 可最小化至系统托盘（双击托盘图标恢复，右键打开菜单、切换 **中文 / English** 界面语言或切换显示器；默认随 Windows 系统语言自动适配，也可通过 `--lang en` / `--lang zh` 指定）。偏好设置自动保存在 `%LocalAppData%\HwndMarimba\settings.json`。

## 命令行诊断与离线预览

```powershell
# 离线自检（不弹窗、不发声，验证音阶/DPI布局/6音色合成/弯音比例/WAV录制/遮挡剔除等 21 项指标）
.\run.cmd --selftest

# 离线渲染 1280×800 预览图（可选 --laser --expanded）
.\run.cmd --render-preview preview.png
```

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
