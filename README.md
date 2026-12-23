# 请大佬加强我的加速器（lyz 加速器）

一个 **Windows 单文件、免登录、免安装、永久免费** 的本地链路优化 / 游戏与开发网络工具。用 C# WinForms 写成，界面全部自绘（深色风、无标准控件），编译出来就是一个 exe，双击即用。

> **本仓库就叫「请大佬加强我的加速器」** —— 欢迎直接改代码、开 Issue、提 PR，把它加强。
> （GitHub 的仓库标识只支持英文，所以地址是 `lyz-accelerator`，中文名用作仓库简介、Release 和本 README 标题。）

## 下载即用

- 直接下编译好的成品：**[lyz-accelerator.exe](https://github.com/LYZ92024/lyz-accelerator/releases/latest/download/lyz-accelerator.exe)**（约 270 KB，双击即用，无需安装、无需登录）
- 或者下**源码 + exe + 图标**的打包：[lyz-accelerator-source-and-exe.zip](https://github.com/LYZ92024/lyz-accelerator/releases/latest/download/lyz-accelerator-source-and-exe.zip)（约 1.1 MB，解压即得全部源码、编译好的 exe 和图标，改完源码跑 `build.bat` 就能重编）
- 全部 Release：<https://github.com/LYZ92024/lyz-accelerator/releases>
- 自己编译：双击 `build.bat`，或见下方「编译」

---

## 功能

| 功能 | 说明 |
| --- | --- |
| 一键加速 | 对多个公共 DNS（阿里 / 腾讯 / 百度 / 114 / CNNIC / Google / Cloudflare）逐个测速，取最快的一主一备写入网卡，并刷新 DNS 缓存、清理 ARP |
| TCP 链路调优 | 开启 autotuning、RSS，关闭启发式限制；按网卡写入 TcpAckFrequency=1、TCPNoDelay=1、TcpDelAckTicks=0（降低小包延迟） |
| 游戏进程提权 | 把 steam / steamwebhelper / RobloxPlayerBeta 等进程提到高优先级；游戏启动后再点一次可自动识别 |
| 实时延迟监测 | 5 条线路（Steam 商店 / Steam 社区 / GitHub 代码库 / GitHub 直连 / Roblox 国际服）持续采样，右侧画实时曲线 |
| GitHub 域名优选 | 用 DoH（阿里 223.5.5.5，失败退 doh.pub）解析 GitHub 官方真实 IP，每个域名最多 6 个候选逐个测 TCP 443，取最快写入 hosts；覆盖 github.com、api、codeload、raw、gist、objects、assets、avatars、user-images、camo 共 10 个域名 |
| 一键启动 | 按左侧所选线路，下方按钮自动切换为「启动 Steam」「启动 Roblox」或「启动 GitHub 网页」 |
| 恢复默认网络 | 一键还原 DNS（回到 DHCP / 原值）、撤销 TCP 调优、恢复进程优先级、移除 hosts 里的 GitHub 段 |

### 备份与可还原（重要）

程序只做**本地链路优化**，不注入流量、不经过任何中转节点。所有改动都可还原：

- DNS 原状态备份：`%AppData%\JifengAccel\backup.txt`
- hosts 原始备份：`%AppData%\JifengAccel\backup.txt.hosts`（首次写 hosts 前创建）
- hosts 只在自己写入的标记段内增删：
  ```
  # >>> JifengAccel GitHub 优化 >>>
  ...
  # <<< JifengAccel GitHub 优化 <<<
  ```
- 点界面里的「恢复默认网络」即可全部撤销；也可以手动删掉上面这段。

---

## 下载即用

仓库根目录的 `lyz加速器.exe` 就是编译好的成品（约 270 KB，Win10/11 64 位）。
想自己改？直接用打包里的源码：`lyz-accelerator-source-and-exe.zip`（源码 + exe + 图标一体）。

1. 双击运行，首次会弹 UAC（改 DNS / hosts / netsh 需要管理员权限）；
2. 点中间「一键加速」，或点底部「加速 GitHub」做域名优选；
3. 想还原就点「恢复默认网络」。

程序为单实例：重复双击只会把已打开的窗口叫到前台。关闭窗口即退出，不会驻留后台。

---

## 自己编译

无需 Visual Studio，用系统自带的 .NET Framework 4.x 编译器即可（C# 5 语法，兼容老系统）：

```bat
build.bat
```

`build.bat` 做的事等价于：

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 ^
  /target:winexe /platform:anycpu /optimize+ ^
  /out:"请大佬加强我的加速器.exe" ^
  /win32icon:app.ico /win32manifest:app.manifest ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  JifengAccel.cs
```

图标可自行替换：`IcoBuilder.cs` 是自写的 PNG→ICO 打包器（输出 16/24/32/48/64/128/256 多尺寸），用法：

```bat
csc /target:exe /out:IcoBuilder.exe /r:System.Drawing.dll IcoBuilder.cs
IcoBuilder.exe logo.png app.ico
```

### 文件说明

| 文件 | 作用 |
| --- | --- |
| `JifengAccel.cs` | 全部逻辑（Net 网络操作 / SelfTest 自检 / MainForm 自绘界面），单文件约 2000 行 |
| `app.manifest` | requireAdministrator + dpiAware + longPathAware |
| `app.ico` / `logo.png` | 程序图标与图标原图 |
| `IcoBuilder.cs` | PNG → 多尺寸 ICO 打包器 |
| `界面预览.png` | 界面截图 |

### 内置自检（排障用）

```bat
lyz加速器.exe --selftest     :: 网卡 / DNS 测速 / 各线路延迟 / 进程 -> selftest.log
lyz加速器.exe --testdns      :: DNS 写入 + 还原验证 -> dnstest.log
lyz加速器.exe --testaccel    :: 完整加速链路（备份→清缓存→写 DNS→TCP 调优→注册表→还原）-> acceltest.log
lyz加速器.exe --testgithub   :: DoH 优选 + 写 hosts 验证 -> ghtest.log
```

---

## 已知限制（诚实说明）

- **没有中转节点**，所以「加速」= 换更快的 DNS、调 TCP 参数、优选 GitHub 的真实 IP、把游戏进程提优先级。跨国游戏（如 Roblox 国际服）如果本地到目标服务器的国际链路本身不通或丢包严重，这个工具无能为力，那种效果必须靠商业加速器的境外节点。
- GitHub 优选写入的 hosts 是**固定 IP**，GitHub 官方 IP 变动时需要重新点一次「加速 GitHub」重新优选。
- 只处理 IPv4 与主网卡的 DNS；多网卡环境可能只优化当前活动网卡。

---

## 欢迎加强（贡献指南）

1. Fork 本仓库；
2. 直接改 `JifengAccel.cs`（单文件，编译只要一行 csc）；
3. 提 PR 说明改了什么、为什么改、测过什么环境。

想加的方向（都还没做，随便挑）：

- DoH 结果缓存 + 定期自动复测，IP 漂移时自动更新 hosts
- 支持 IPv6 / 多网卡
- 更多平台线路（Docker Hub、npm、PyPI、HuggingFace 等）的优选
- 自绘 UI 的动效与主题（浅色模式）
- 把 DNS 测速改成并发 + DoH 直测，提升一键加速速度

---

## License

MIT —— 随便用、随便改、随便再发布，保留版权声明即可。
