<p align="center">
  <img src="assets/logo.png" width="116" alt="PCoreBinder 芯片标志">
</p>
<h1 align="center">PCoreBinder</h1>
<p align="center"><strong>游戏优先用大核，指定后台用小核</strong><br>
Windows 11 x64 · Intel 混合架构 · 单文件托盘工具 · MIT</p>

PCoreBinder 按游戏进程名自动设置 CPU 亲和性。你也可以只调整浏览器、下载器等后台应用，让游戏继续由 Windows 调度。主界面使用 .NET Framework WPF 实现 WinUI 3 风格的 Fluent 控件，在支持的系统上启用原生 DWM 云母背景。托盘菜单使用 Windows Forms。

<p align="center">
  <img src="assets/preview.png" width="960" alt="总览与预设页，显示大小核分布、自动监控开关与游戏清单">
</p>

截图中的游戏、进程状态、PID 和日志均为演示数据。实际效果取决于处理器、游戏和后台负载，建议在同一场景下比较开启前后的帧时间。

## 首次使用

1. 从仓库的 **Releases → v1.0.0 → Assets** 下载 `PCoreBinder.exe`，或[从源码一键编译](#从源码一键编译)。把程序放在自己可写、其他普通用户不能修改的独立目录。
2. 核对文件来源后启动。正式版通过应用清单请求管理员权限，Windows 可能显示 UAC 确认。配置保存在程序旁的 `config.json`。
3. 在 **总览与预设** 添加游戏主程序的 `.exe`，保持预设和自动监控开启。若不确定哪个是主程序，先启动游戏，在 **运行进程** 按窗口标题查找。规则按进程文件名匹配，同名的多个实例都可能命中。
4. 首次建议保留默认的 3 秒缓冲。程序每 3 秒巡检一次，从首次发现进程时开始计时，在满足延迟后的巡检中尝试绑定。可在 **安全与设置** 查看结果。

关闭窗口会收起到系统托盘。双击托盘图标或再次启动程序即可打开主界面。要结束监控并按默认设置还原，右键托盘图标，选择 **彻底退出 PCoreBinder**。

## 四个功能页

| 页面与截图 | 用法 |
| --- | --- |
| [总览与预设](assets/screenshots/01_overview_presets.png) | 在矩阵中查看每个逻辑处理器的类型，添加、停用或立即绑定游戏，查看已绑定、已压小核和熔断数量。 |
| [运行进程](assets/screenshots/02_running_processes.png) | 按进程名、窗口标题或 PID 搜索，手动绑大核、切回全核或加入预设。选择倒计时绑定后，在 3 秒内切回游戏。 |
| [后台压小核](assets/screenshots/03_background_ecore.png) | 勾选需要限制的应用，手动压入 E-Core，或开启游戏联动。联动默认关闭。使用“快照原样还原”撤销后台调整。 |
| [安全与设置](assets/screenshots/04_security_settings.png) | 选择硬绑定或 CPU Sets 软引导、仅用物理大核主线程、启动延迟、静默通知和退出还原，查看运行日志。 |

**游戏联动何时生效？** 自动监控和游戏联动均开启时，检测到已启用的预设游戏就会处理勾选的后台规则。最后一个匹配游戏退出后，程序会尝试撤销联动产生的调整。手动压小核的应用可在后台页一并还原。

**“全核”和“快照原样还原”有什么区别？** “全核”将目标的硬亲和性设为全部可用核心。“快照原样还原”会尝试恢复后台应用此前的硬亲和性或默认 CPU Sets。假如浏览器原本只能用 CPU 2–5，还原时应回到 CPU 2–5。快照只保存在内存中，强制结束程序、断电或目标拒绝访问都可能导致无法还原。

## 大小核和超线程识别

[拓扑服务](src/CpuTopologyService.cs) 在启动时读取 Windows 的 [CPU Set 拓扑字段](https://learn.microsoft.com/zh-cn/windows/win32/api/winnt/ns-winnt-system_cpu_set_information)，按 `LogicalProcessorIndex` 排序。程序把最高 `EfficiencyClass` 归为 P-Core，其余归为 E-Core，再按逻辑编号生成位掩码，并保留系统分配的 CPU Set ID。一个格子对应一个逻辑处理器。

以 i9-13900HX 为例，假设 Windows 将 8 个大核排在 16 个小核之前。

| 超线程 | 大核逻辑处理器 | 小核逻辑处理器 | “仅绑定物理大核主线程” |
| --- | --- | --- | --- |
| 关闭 | CPU 0–7，`0xFF` | CPU 8–23，`0xFFFF00` | 使用全部 8 个大核线程 |
| 开启，且每个大核有两个线程 | CPU 0–15，`0xFFFF` | CPU 16–31，`0xFFFF0000` | 每个大核只选一个线程，共 8 个 |

实际编号以系统报告为准。程序按 `CoreIndex` 识别同一物理大核上的线程，选编号最小的线程作为主线程，无需手动填写奇偶编号。更改 BIOS 设置并重启后，程序会重新计算。若只有一个能效等级，后台压小核不可用。当前版本只处理单个处理器组的 64 位掩码，遇到多组或无法确认拓扑时暂停绑定。

默认使用 `SetProcessAffinityMask` 限制可运行的逻辑处理器。可选的 [CPU Sets](https://learn.microsoft.com/zh-cn/windows/win32/procthread/cpu-sets) 模式通过 `SetProcessDefaultCpuSets` 指定进程默认 CPU 集合。软引导受 Windows 调度器和线程自身设置影响，仅查看硬亲和性掩码无法判断软引导是否生效。

## 五重反作弊与进程保护

1. **限定会话。** 跳过 Session 0 系统服务、其他用户会话和程序自身，无法确认会话时放弃操作。
2. **豁免关键进程。** [保护清单](src/AntiCheatGuard.cs) 覆盖桌面外壳、窗口合成、音频链路及已知反作弊组件。命中清单时跳过。程序不加载驱动、不注入代码、不读写目标进程内存。
3. **只申请必要权限。** 查询只用 `OpenProcess(0x1000)`，设置时使用 `0x1200`。通过 `QueryFullProcessImageName`、`GetProcessTimes` 和 `GetProcessAffinityMask` 核对目标与原有设置。
4. **拒绝访问即熔断。** 遇到 `ERROR_ACCESS_DENIED (5)`，按 PID 和创建时间记录该进程实例，停止重试。如果连创建时间也无法取得，则保守跳过该 PID，直到巡检确认其已消失。拒绝访问也可能由系统权限导致。
5. **保护前台，按实例还原。** [后台规则](src/ProcessMonitorService.cs) 只处理勾选项，豁免当前前台窗口和所有预设游戏。首次修改时记录原设置。后台应用切到前台后，巡检会尝试还原。写回前核对实例，防止把旧快照写给复用相同 PID 的新进程。

请先查阅游戏及平台的使用规则。保护清单无法覆盖所有反作弊方案，也不保证任何游戏的兼容性。若游戏拒绝访问，保留其原有调度设置即可。

### 火绒等安全软件提示

本项目的自编译程序没有代码签名，正式版会请求管理员权限并调用进程管理接口，可能触发安全软件提示。出现告警时先暂停运行，查看检测名称、文件路径与隔离记录，再核对源码、构建过程和文件来源。可通过以下命令计算本机文件摘要，与可信发布方提供的同一文件摘要比较。

```powershell
Get-FileHash .\PCoreBinder.exe -Algorithm SHA256
```

仅凭“未签名”无法判断告警是否为误报。来源存疑时请勿放行，可以向安全软件厂商提交复核。

## 从源码一键编译

使用 Windows 11 x64 和 Windows PowerShell 5.1，在源码根目录运行下方命令。构建使用系统 .NET Framework 的 64 位 C# 5 编译器 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，无需安装 Visual Studio 或还原 NuGet 包。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -RunVerify -ScreenshotDir ".\assets\screenshots"
```

[构建脚本](build.ps1) 先编译 [图标生成器](tools/IconGen.cs)，再分两阶段生成程序。

1. 以 `asInvoker` 清单生成临时验证包。亲和性测试只操作验证进程自身，并验证保护清单和 JSON 配置往返。检查根目录 `selftest_result.txt` 末行为 `[RESULT] ALL_TESTS_PASSED`。四张演示图输出到 `assets/screenshots/`。
2. 使用[正式清单](src/app.manifest)生成根目录的 `PCoreBinder.exe`，等待 3 秒后检查文件是否仍然存在。只需编译时，可省略 `-RunVerify` 和 `-ScreenshotDir`。

更新 README 预览图时，将总览页复制到 `assets/preview.png`。

```powershell
Copy-Item .\assets\screenshots\01_overview_presets.png .\assets\preview.png -Force
```

## 发布到 GitHub

仅维护者需要此步骤。先安装 Git 和 GitHub CLI，以目标账号完成 `gh auth login`。检查要公开的提交历史及截图，确认当前分支为 `main`、工作区干净，且已从当前提交构建并验证正式程序，然后运行以下命令。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\publish-github.ps1
```

[发布脚本](publish-github.ps1) 在缺少 `origin` 时会创建当前账号下的 **公开仓库** `PCoreBinder` 并推送。已有 `origin` 时，脚本核对地址再推送 `main`。首次发布会创建 `v1.0.0`，重复发布同一提交时会替换同名附件。若远端版本标签指向另一提交，脚本停止更新附件。程序文件、个人配置与自检结果均由 [Git 忽略规则](.gitignore) 排除。

## 许可证

Copyright (c) 2026 fl0AT。项目采用 [MIT License](LICENSE)。分发软件副本或实质性部分时请保留版权声明和许可文本。
