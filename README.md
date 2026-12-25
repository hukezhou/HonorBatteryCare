# BatteryCare · 荣耀电脑管家电池管理剥离版

把荣耀电脑管家里真正有用的电池功能单独拿出来，做成一个不依赖荣耀服务、驱动或 DLL 的小程序。卸载荣耀电脑管家后仍然可用。

> **本机型号：DRA-54 —— 已实测通过 ✅**

## 功能

- **充电上限 / 电池安全管理**
  - 家用：起充 40%，停充 70%（最护电池）
  - 办公：起充 70%，停充 90%
  - 差旅：起充 95%，停充 100%
  - 自定义：起充 0–95%，停充 40–100%
  - 一键“恢复充满 95↔100”
- **电池健康**
  - 当前电量、充放电状态
  - 剩余容量、满充容量、设计容量
  - 健康度、循环次数、电压、功率、电池型号
- **充电弹窗提醒**
  - 接通电源
  - 达到充电上限、暂停充电
  - 电池已充满
  - 切换为电池供电
- **开机自动恢复**
  - 登录时由计划任务自动写回阈值
  - 卸载电脑管家、重启或固件重置后仍会自动恢复
- **Fn 快捷键（替代荣耀 OSD）**
  - Fn+F7：切换默认麦克风静音（Windows Core Audio），同步 F7 按键指示灯（麦克风开启亮、静音灭）
  - Fn+F8：关闭/开启内置 Honor Camera（PnP 设备禁用/启用）
  - Fn+F10（原打开电脑管家键）：打开 BatteryCare 主界面
  - 通过 Windows ACPI WMI `OemWMIEvent` 的 `Force` 事件码识别，纯系统接口，不依赖荣耀服务
- **手机投屏（scrcpy）**
  - 自动发现本目录 `scrcpy\` 下或 winget/PATH 安装的 `scrcpy.exe` / `adb.exe`
  - 列出 USB / 无线调试已授权设备，一键启动 scrcpy 投屏窗口
  - 支持无线投屏与同网段多设备：Android 11+ 优先使用系统原生“无线调试”（TLS + mDNS 动态端口，USB 首次自动信任当前 Wi-Fi 并配置；Android 13+ 重启后可由手机助手自动恢复），失败时回退 `adb tcpip 5555`；“刷新设备”或“无线投屏”会先查 mDNS、再尝试上次地址/热点网关/ARP 邻居/同网段 5555 端口发现并列出所有设备，失败时才弹出地址输入框
  - USB 重新接入时后台自动恢复无线连接；Android 13+ 手机重启后也可通过 mDNS 自动重连（详见下文“手机投屏（scrcpy）”与“原生无线调试与重启恢复”）
  - 主界面内部滚动位置在点击任意按钮、复选框或单选框后保持不变（不会因为按钮启停/焦点变化跳回上方），不需要每次重新用滚轮拉回下方
  - 支持手动选择 `scrcpy.exe` 路径，支持通过 winget 安装 scrcpy
- **找手机**
  - 点击“找手机”让当前选中的手机循环响铃、后置闪光灯闪烁并全屏彩色闪屏；优先自动建立无线 ADB，失败自动回退 USB
  - 再次点击“停止找手机”、在手机屏幕上点按或等待 60 秒自动停止；首次使用通过 ADB 自动安装几十 KB 的手机端辅助组件
  - 手机端辅助组件同时负责 Android 13+ 原生无线调试的开机恢复；Android 12 及以下不会常驻后台

## 依赖

- Windows 10 / 11（64 位）
- .NET Framework 4.8（Windows 10 1903 之后系统自带）
- 管理员权限（读写固件接口需要）

**不需要**：荣耀电脑管家的服务、`HNOs2ECx64` 驱动、任何荣耀 DLL。

实现方式：调用 Windows 自带的 ACPI WMI 接口

```
root\WMI:OemWMIMethod.InstanceName='ACPI\PNP0C14\HWMI_0'
方法：OemWMIfun
读取：u8Input = [03 11]
写入：u8Input = [03 10 起充 停充]
```

该 ACPI 设备由 Microsoft `WmiAcpi` 提供，卸载电脑管家不会删除它。

## 使用

1. 右键 `BatteryCare.exe` → **以管理员身份运行**（程序本身已声明需要管理员权限，双击也会弹 UAC）。
2. 第一次启动会读取电脑管家现有的电池设置，默认沿用当前模式（通常是家用 40↔70）。
3. 选择模式或拖动自定义滑条，点“应用”立即生效。
4. 勾选“登录时自动恢复充电上限”会创建一个当前用户的高权限计划任务。
5. 关闭窗口会最小化到托盘，继续监控和提醒；托盘右键可打开主界面、应用、恢复充满或退出。
6. 主窗口为固定尺寸、最大化按钮已禁用，避免高 DPI 缩放后布局错乱；内容较多时在主界面内部滚动。
7. 主界面内容较多时在主界面内部滚动；点击任意按钮、复选框或单选框后，右侧滚动条位置保持不变，不会自动跳回最上方。

## 卸载荣耀电脑管家

建议顺序：

1. 先运行一次本程序，确认当前模式和自动恢复任务正常。
2. 正常卸载荣耀电脑管家（设置 → 应用 → 荣耀电脑管家，或运行 `C:\Program Files\HONOR\PCManager\UninstallGuide.exe`）。
3. 卸载程序可能把充电阈值恢复成 100%。下次登录时，本程序的计划任务会自动写回你保存的模式；也可以立即打开本程序点“应用”。
4. 电脑管家卸载后，本程序仍然可以读写阈值；它不需要荣耀的 EC 驱动。
5. 如果卸载后想彻底清理本程序：取消勾选“登录时自动恢复”，退出程序，删除本文件夹；可选删除 `C:\ProgramData\HonorBatteryCare`（设置和日志）。

## 应急恢复

如果设置了较低上限、临时需要充满：

- 打开程序，点“恢复充满 95↔100”；或
- 管理员命令行运行：`BatteryCare.exe --full`

这会把硬件阈值改为 95↔100，下次登录计划任务仍会按你保存的模式写回。若想永久恢复普通充电，在主界面选择“差旅”，点“应用”。

## 命令行（诊断/自动化）

所有命令都需要管理员权限：

| 命令 | 作用 |
| --- | --- |
| `BatteryCare.exe --diagnose` | 弹窗显示电池、WMI、驱动服务、任务诊断 |
| `BatteryCare.exe --diagnose --silent` | 静默诊断，写入 `%ProgramData%\HonorBatteryCare\diagnose.log` |
| `BatteryCare.exe --selftest --silent` | 写入 95/100、读回、恢复原值；测试接口用 |
| `BatteryCare.exe --apply` | 静默应用当前保存的模式 |
| `BatteryCare.exe --full` | 静默设置 95/100（应急充满） |
| `BatteryCare.exe --install-task` | 安装/更新开机自动恢复任务 |
| `BatteryCare.exe --remove-task` | 删除开机自动恢复任务 |
| `BatteryCare.exe --test-toast` | 显示一条测试弹窗，7 秒后退出 |
| `BatteryCare.exe --hotkey-probe 60` | 监听 60 秒 Fn 快捷键 WMI 事件，写入 `hotkey_probe.log` |
| `BatteryCare.exe --test-mic` | 切换一次默认麦克风静音并同步 F7 指示灯，测试后恢复原状态 |
| `BatteryCare.exe --test-camera` | 关闭并重新开启 Honor Camera，验证后恢复原状态 |

日志/配置目录：`C:\ProgramData\HonorBatteryCare\`

- `settings.ini`：模式、自定义阈值、开关
- `app.log`：运行日志
- `diagnose.log`：最近一次诊断结果
- `selftest.log`：最近一次自检结果

## Fn 快捷键说明

- 识别方式：`root\wmi` 中的 `OemWMIEvent`，事件 `Force` 属性即键码（实测 647=麦克风、648=摄像头、650=原电脑管家键）。
- 麦克风：切换 Windows 默认录音设备静音，所有使用默认麦克风的应用都会受影响；同时通过 BIOS WMI 指令 `MICMUTE_LED_SET`（`0x00000B04`，输入 `[0x04,0x0B,0/1]`）同步 F7 按键指示灯，并在启动、外部静音变化和切换默认麦克风后自动校准。
- 摄像头：通过配置管理器禁用/启用 Honor Camera 设备；关闭后相机应用会提示找不到摄像头，重启后保持关闭状态，再按一次恢复。
- 主界面“Fn 快捷键”卡片可关闭该功能；`settings.ini` 中对应 `Hotkeys=false`。
- 目前只接管能在日志里稳定看到的键码；未识别的 Fn 键会记录到 `app.log`，不会做危险操作。

## 计划任务

任务名：`HonorBatteryCare_AutoStart`

- 触发：当前用户登录时
- 运行级别：最高权限（HighestAvailable）
- 动作：`"本目录\BatteryCare.exe" --autostart`

查看：

```powershell
schtasks /Query /TN "HonorBatteryCare_AutoStart" /V /FO LIST
```

删除（也可以取消程序里的勾选）：

```powershell
schtasks /Delete /TN "HonorBatteryCare_AutoStart" /F
```

## 手机投屏（scrcpy）

- 依赖外部开源工具 scrcpy；本目录的 `scrcpy\scrcpy-win64-v5.0.1\` 是已安装的 5.0.1 发行包，其中 `scrcpy.exe` 是 BatteryCare 的定制客户端（源码与构建说明见 `scrcpy-src\README-batterycare.md`）。
- 使用步骤（USB）：
  1. 手机打开“开发者选项 → USB 调试”；
  2. USB 连接电脑，在手机弹窗点“允许 USB 调试”；
  3. BatteryCare 主界面滚动到“手机投屏（scrcpy）”，点“刷新设备”；
  4. 选择已授权设备，点“开始投屏”；关闭 scrcpy 窗口即结束。
- 无线投屏：
  1. **首次推荐流程（原生无线调试优先）**：手机与电脑连接同一 Wi-Fi（或电脑连接手机热点），先用 USB 连接并授权 USB 调试。BatteryCare 检测到 USB 手机后会自动安装/更新手机端辅助组件，读取手机 Wi-Fi IP，通过辅助组件查询当前 Wi-Fi 的 BSSID，再以 shell 身份调用系统 `IAdbManager.allowWirelessDebugging(true, BSSID)` 信任当前网络并开启原生“无线调试”；随后用 `adb mdns services` 找到 `_adb-tls-connect._tcp` 广播的动态 TLS 端口并执行 `adb connect`。成功后即可拔掉 USB 线。该流程复用 USB 已授权的电脑 ADB 公钥，不需要再输入 `adb pair` 配对码；也可在“设备”下拉框选择 USB 设备后手动点“无线投屏”，或等待后台自动恢复。
  2. **兜底（Android 11+ 原生失败或旧系统）**：自动读取手机无线 IP，执行 `adb tcpip 5555` 与 `adb connect <IP>:5555`，等待设备授权可用后以 `-s <IP>:5555` 启动 scrcpy。Android 10 及更早系统只走这条路径。
  3. **再次使用**：若下拉框中已有 `NOH AN00 · 无线已授权 (IP:端口)`，选中后点击“开始投屏”或“无线投屏”即可直接无线启动，无需再次执行 USB 切换。
  4. **刷新设备与自动发现**：点击“刷新设备”会在 `adb devices` 基础上执行完整局域网发现，按顺序检查：
     - mDNS 发现的原生无线调试地址（`_adb-tls-connect._tcp`，每次开启端口都会变化）；
     - 上次成功连接的地址（`settings.ini` 的 `ScrcpyWirelessAddress`）；
     - 电脑默认网关（电脑连接手机热点时通常就是手机 IP）；
     - ARP 邻居表中的局域网地址；
     - 本机 WLAN/以太网所在 `/24` 网段的 TCP `5555` 端口短时并发探测（排除 VPN/虚拟网卡，不后台扫描）。
     发现过程不会命中第一台就停止：所有候选都会执行 `adb connect` 并通过 `adb devices -l` 验证，已授权设备保留在 adb 中并全部填入下拉框（刷新前的选中项尽量保留）；未授权设备也会显示并提示在手机上点“允许调试”。点击“无线投屏”也使用同一套发现逻辑，发现多台时弹出设备列表选择，只有一台直接连接；需要约 3–4 秒。启动时和投屏结束后的自动刷新仍只做快速 `adb devices`，不扫描局域网。
  5. **USB 自动恢复**：后台每 3 秒检查 USB 已授权手机；如果该手机还没有任何无线连接，Android 11+ 先尝试原生无线调试（重新信任当前 Wi-Fi + mDNS TLS），失败后回退 `adb tcpip 5555`，成功后刷新下拉框、保存 `ScrcpyWirelessAddress` 并提示可以拔掉 USB 线。
  6. **手动兜底**：只有自动发现全部失败时才弹出地址输入框（预填上次地址），可输入 `IP[:端口]`（默认 5555，仅支持 IPv4 或主机名）；BatteryCare 执行 `adb connect` 后刷新并启动。自动发现成功后会把地址保存到 `settings.ini` 的 `ScrcpyWirelessAddress`，下次优先尝试。
  7. **限制**：手机和电脑需处于同一 Wi-Fi/局域网，路由器不能开启客户端隔离；原生无线调试端口每次变化，必须依赖 mDNS（或重新刷新/自动恢复）；老式明文 `adb tcpip 5555` 仅建议在可信局域网使用；局域网端口探测可能被个别安全软件提示，可取消后手动输入地址。
  8. 无线模式下定制标题栏（音源切换、图钉）、底部三键条与 USB 完全一致；隐藏音频子进程同样通过 `-s IP:端口` 连接，切换音源或关闭投屏时照常启停。无线连接断开时 scrcpy 会退回设备断开流程并退出。

## 原生无线调试与重启恢复

- **Android 13+**：手机重启后，手机端辅助组件（`BootReceiver` → `WirelessBootJobService`）由系统 `JobScheduler` 在 `BOOT_COMPLETED` 后等待 Wi-Fi 连接，写入 `Settings.Global.ADB_WIFI_ENABLED=1`，之后每 15 分钟检查一次以处理 Wi-Fi 重连；Android 13+ 已修复信任网络解析 bug，会保留“始终允许此网络”的 BSSID 记录，系统随即启动 TLS 服务并广播 `_adb-tls-connect._tcp`。BatteryCare 在没有 USB/无线设备时每 8 秒查询一次 mDNS，发现后自动连接并更新设备列表。辅助组件需要的 `WRITE_SECURE_SETTINGS` 权限由 BatteryCare 在 USB 连接时通过 `pm grant` 自动授予。该路径按 AOSP Android 13+ 机制实现；当前开发机只有 Android 12 手机，Android 13+ 的整机重启流程尚未实机验证。
- **Android 11/12（含本机 NOH-AN00 Android 12）限制**：
  - AOSP Android 11/12 的 `AdbKeyStore.getTrustedNetworks()` 解析 bug 会让“始终允许此网络”的 BSSID 记录在重启后失效；同时本机荣耀/华为 Android 12 的 SystemUI 缺少 `com.android.systemui/.wifi.WifiDebuggingActivity` 网络确认界面，系统尝试弹出确认失败后会立即把 `adb_wifi_enabled` 改回 0。
  - 手机端辅助组件只有 `WRITE_SECURE_SETTINGS`，无法调用需要 `MANAGE_DEBUGGING`（signature|privileged）的 `allowWirelessDebugging`；无 root 的第三方 App 无法在 Android 11/12 重启后独立恢复原生无线调试。老式 `adb tcpip 5555` 同样无法持久化（`persist.adb.tcp.port` 不允许 shell 写入，系统没有 `su`）。
  - 实测 Android 12：通过 USB 执行 `service call adb 4 i32 1 s16 <BSSID>` 可开启原生无线调试，系统会广播 `_adb-tls-connect._tcp`，BatteryCare 能以 TLS 连接并投屏/找手机；但重启后信任网络丢失，必须再插入 USB 一次，BatteryCare 才能重新信任当前网络并恢复无线，随后即可拔掉 USB。
  - 因此本机 Android 12 的实际策略是：**重启后插入 USB 数秒（或保持 USB 连接）→ BatteryCare 自动恢复无线 → 拔掉 USB**。Android 13+ 手机或升级系统后可使用全自动无 USB 恢复。
  - 更换路由器的 BSSID（例如换了 Mesh 节点/路由器）后需要重新通过 USB 信任一次；Android 13/14 仍按 BSSID 匹配已信任网络。
- 支持在投屏窗口中使用电脑中文输入法直接输入到手机当前焦点的输入框：
  - 中文、全角标点、emoji 等非 ASCII 字符通过定制 scrcpy 客户端的剪贴板粘贴通道（`SET_CLIPBOARD` + `KEYCODE_PASTE`）注入；英文、空格继续走原始按键事件，数字、ASCII 标点、回车、退格、快捷键保持原有方式。连续到达的输入法文本会在客户端短暂合并，中文后立即按回车/退格也能保持顺序。
  - 中文注入不会覆盖电脑剪贴板；手机剪贴板会保留最近一次中文输入片段。个别忽略 Android 粘贴键（`KEYCODE_PASTE`）的自定义输入框可能仍无法输入，可改用手机端长按粘贴或手动输入。
- 投屏窗口内部底部内置大号三键导航条：`返回`、`主页`、`多任务`。
  - 三键条直接绘制在 scrcpy 自己的窗口中，不创建外部窗口/套壳；高度约 40 点（200% 缩放约 80px），图标同步放大，支持悬停/按下高亮。
  - 窗口客户区自上而下划分为：自绘标题栏、手机画面区域、底部三键条。手机画面始终等比居中绘制在中间区域，缩放窗口、最大化或全屏时三键条不会遮住手机画面；窗口比例不匹配时画面两侧/上下留黑边。
  - 点击通过 scrcpy 控制通道发送 `BACK` / `HOME` / `APP_SWITCH`，不修改手机系统导航方式，手机端保持默认导航；只在电脑投屏里多出这三个键。
  - 相机模式、OTG、`--no-control`、鼠标捕获模式、设备断开时不显示。
- 定制投屏窗口使用自绘标题栏（仍在同一个 scrcpy 窗口内，替代原生标题栏）：
  - 标题栏右侧依次为：音源切换、图钉、最小化、最大化/还原、关闭；五个按钮高度/宽度/悬停/按下风格一致，遵循 Windows 浅色/深色主题，关闭按钮悬停为红色。
  - 音源切换图标位于图钉左侧：扬声器加声波表示“电脑端播放”（默认），手机加声波表示“留在手机端”。点击图标切换当前输出，两个音源互斥、不会同时出声；切换只启停隐藏的纯音频子进程，不关闭也不重启投屏窗口，手机画面、底部三键条不受影响。每次启动投屏默认电脑端播放，不保存切换结果。
  - 音源切换采用“主窗口只负责视频/控制 + 隐藏音频子进程按需启停”的方式实现，不依赖 Android 13 的 `--audio-dup`，因此本机 Android 12 手机也可在电脑端与手机端之间切换；主窗口关闭或异常退出时，隐藏音频子进程会通过 Windows Job Object 一并结束。
  - 图钉位于最小化左侧：深色实心表示窗口当前 always on top，空心轮廓表示普通窗口；点击图钉立即切换当前投屏窗口置顶状态；每次启动投屏默认是普通窗口（空心图钉），不保存置顶状态。
  - 标题栏空白区域支持拖动窗口和双击最大化/还原；窗口边缘支持缩放；最小化、最大化/还原、关闭均可用（Windows 11 的贴靠布局浮窗因采用自绘标题栏未实现）。
  - BatteryCare 界面不再提供“投屏窗口置顶”复选框和 `ScrcpyAlwaysOnTop` 配置项；投屏窗口的置顶完全由图钉控制，音源切换只在定制 scrcpy 标题栏中提供。
- 也可以点击“选择 scrcpy...”指定其他 `scrcpy.exe`；路径保存到 `settings.ini` 的 `ScrcpyPath`。三键条和标题栏音源切换属于本目录的定制 scrcpy，指定其他官方 scrcpy 时没有三键条和音源切换图标，但可使用 scrcpy 原生操作（右键返回、中键主页、`Alt+S` 多任务）。
- 原始 5.0.1 客户端备份在 `scrcpy-src\original\scrcpy-5.0.1-original.exe`。
- 找不到 scrcpy 时可点“安装 scrcpy”（调用 winget 安装 `Genymobile.scrcpy`）。
- 日志：`C:\ProgramData\HonorBatteryCare\scrcpy.log`（scrcpy 输出）和 `app.log`。

## 找手机

- 位置：主界面“手机投屏（scrcpy）”区域、“无线投屏”右侧的“找手机”按钮；作用于“设备”下拉框中当前选中的已授权手机，USB 或无线均可。
- 连接策略（无线优先）：
  1. 当前选中的是已授权无线设备时直接使用无线 ADB；
  2. 当前选中的是 USB 设备且没有正在投屏时，Android 11+ 优先自动准备原生无线调试（信任当前 Wi-Fi + mDNS TLS 动态端口），失败或旧系统再回退 `adb tcpip 5555` 与 `adb connect <IP>:5555`；验证成功后通过无线 ADB 启动，并把下拉框切到无线设备、更新 `ScrcpyWirelessAddress`；
  3. 无线建立失败（手机未连 Wi-Fi、不同网络、隔离、未授权等）时自动回退 USB ADB 继续执行，并在状态栏/日志中说明；
  4. 当前有投屏窗口正在运行时，为避免中断现有连接，不自动重启 ADB，直接使用当前通道。
- 首次点击（或首次 USB 自动恢复无线）时 BatteryCare 会通过 ADB 安装内嵌的手机端辅助组件 `com.batterycare.findphone`（约 99 KB，版本 6 / 1.5，随 BatteryCare 更新覆盖安装），并授予相机、`WRITE_SECURE_SETTINGS`、位置/附近 Wi-Fi 权限。部分荣耀/华为手机首次安装需要在手机上允许“ADB 安装应用”。
- 辅助组件的运行方式：
  - **Android 12 及以下不常驻**：只有点击“找手机”时由 ADB 显式启动一个前台界面，停止后界面退出，系统缓存进程也会很快回收；没有桌面图标、没有常驻通知、没有常驻后台 Service。
  - **Android 13+ 仅做轻量开机检查**：`BOOT_COMPLETED` 后由系统 `JobScheduler` 在 Wi-Fi 可用时写一次 `adb_wifi_enabled=1`（之后每 15 分钟检查一次以处理 Wi-Fi 重连），用于重启后自动恢复原生无线调试；不会保持常驻进程或通知。Android 12 及以下该任务直接跳过。
  - 辅助组件还提供只读查询当前 Wi-Fi BSSID/SSID 的无界面查询 Activity（`WirelessInfoActivity`，另保留 `ACTION_QUERY_BSSID` 广播接收器），供 BatteryCare 在 USB 连接时初始化原生无线调试信任网络；不读取其他数据。
  - 找手机界面启动后循环播放内置找手机铃声（`USAGE_ALARM`，会临时把闹钟音量调到最大并在停止时恢复）、控制后置闪光灯按约 2–3Hz 闪烁、全屏循环变换红/绿/蓝/黄/紫/白颜色。
  - 支持锁屏/息屏时亮屏显示；点击手机屏幕上任意可见区域、电脑再次点击“停止找手机”（按钮变为“停止找手机”）或 60 秒超时都会停止并关闭铃声/闪光灯。
  - 电脑端停止使用包内广播 `com.batterycare.findphone.ACTION_STOP`，界面已退出时不会重新点亮屏幕。
  - **手机端停止后电脑按钮自动恢复**：每次启动“找手机”都会带一个唯一 `runId`，BatteryCare 同时监听该手机 `adb logcat` 中 `BatteryCareFindPhone` 的新停止事件（按 `runId` 精确匹配，不是状态轮询）。当你在手机屏幕上点按停止、手机端超时或点击界面按钮停止时，电脑端“停止找手机”自动恢复为“找手机”，状态栏与日志同步提示；PC 端 62 秒定时器仍作为兜底。
  - 不需要时可在电脑上执行 `adb uninstall com.batterycare.findphone` 卸载；下次点击“找手机”或 USB 自动恢复无线时会重新自动安装。
- 限制：
  - 手机后置闪光灯通常是白色单色 LED，Android 没有让物理闪光灯变色的通用接口，所以**颜色变化通过手机屏幕全屏频闪实现**，闪光灯只做白光明暗闪烁。
  - 个别机型或相机被占用时可能无法开启闪光灯，此时屏幕彩色闪屏和铃声仍会工作。
  - 手机处于勿扰模式并禁止闹钟/提醒音量时可能影响铃声；连接蓝牙耳机时声音可能路由到蓝牙设备。
## 已验证机型

- **电脑本机型号：DRA-54（Windows 11）—— 已实测通过 ✅**
- **测试手机：荣耀 NOH-AN00（Android 12）** —— 实测通过：USB 选中时自动优先原生无线调试（BSSID 信任 + mDNS TLS 动态端口）或回退 `5555`、无线直连、原生 TLS 下 scrcpy 投屏与找手机、辅助组件首次安装与版本升级（v6）、响铃（`USAGE_ALARM` MediaPlayer 播放）、闪光灯开关日志、屏幕多色轮换、电脑停止、手机界面按钮/点按停止后电脑端按钮自动恢复、锁屏/息屏唤醒、60 秒自动停止及按钮恢复。

## 故障排查

- **提示“当前实际：未读取到”**：先确认是管理员运行；点“接口诊断”查看详细错误。检查 `Winmgmt` 服务是否正常，必要时重启。
- **写入失败**：查看 `%ProgramData%\HonorBatteryCare\app.log`。常见原因是 UAC 未确认、固件接口被安全软件拦截、或 BIOS 更新改变了接口。
- **卸载后仍充到 100%**：说明计划任务没有写回。打开程序点“应用”，或管理员运行 `BatteryCare.exe --apply`；再检查任务是否存在。
- **弹窗不出现**：确认“充电弹窗提醒”已勾选；系统专注助手/勿扰模式不会影响本程序的右下角弹窗，但可能被其他全屏程序遮挡。
- **健康度显示 N/A**：设计容量来自 Windows 电池报告；运行一次“接口诊断”后重试；某些机型不提供该字段。
- **无线投屏连接失败**：确认手机与电脑处于同一 Wi-Fi/局域网（或电脑连接手机热点），路由器未开启客户端隔离，并保持 USB 连接数秒让 BatteryCare 自动恢复无线（或手动点“刷新设备/无线投屏”）。程序会先查 mDNS 原生无线调试，再尝试上次地址、热点网关、ARP 邻居和本机所在 `/24` 网段的 TCP 5555 端口；Android 11/12 重启后、或手机换了 Wi-Fi BSSID 后需要先插入 USB 一次重新信任网络。若原生无线调试初始化失败，日志会写明原因并自动回退 `adb tcpip 5555`；详细输出在 `app.log` 和 `scrcpy.log`。
- **重启后没有插 USB，无线没有自动恢复**：Android 11/12 存在系统限制（信任网络重启丢失 + 部分荣耀/华为系统缺少确认界面），这是当前无 root 条件下无法绕过的；请插 USB 数秒等待自动恢复后再拔掉。Android 13+ 可由手机助手开机自动开启原生无线调试（本机没有 Android 13+ 实机验证）。
- **投屏时电脑中文输入法打不出中文**：本目录的定制 `scrcpy.exe` 已支持，中文等非 ASCII 文本会自动改走剪贴板粘贴通道；请确认“选择 scrcpy...”没有被改成官方 scrcpy（官方客户端对中文等字符仍可能报 `Could not inject char u+...`）。若某些 App 的自定义输入框不响应 Android 粘贴键，可改为手机端长按粘贴或手动输入。
- **找手机失败或没有闪光灯/声音**：
  - 首次使用失败时确认手机已解锁并允许通过 ADB 安装应用；授权调试后重试，日志在 `app.log`。
  - 若屏幕彩色闪屏正常但闪光灯不闪，检查是否被其他应用占用相机，或系统限制了手电筒；查看 `adb logcat -s BatteryCareFindPhone:*`。
  - 无线建立失败已自动回退 USB；如需强制无线，先确认手机与电脑同一 Wi-Fi 且 USB 调试已授权，再重新点击“找手机”。
  - 手机端点按屏幕/超时停止后，电脑端按钮会通过 logcat 停止事件自动恢复为“找手机”；若极少数机型 adb logcat 不可用，最迟 62 秒 PC 定时器兜底恢复，期间也可再点一次“停止找手机”复位。

## 源码与构建

源码在 `src\`，使用 .NET Framework 4.8 / WinForms。构建需要 .NET SDK（本机已安装）；手机端辅助组件还需要 JDK（`javac`）和 Android SDK（默认查找 `D:\Android\Sdk`，或设置 `ANDROID_SDK_ROOT`）：

```powershell
powershell -ExecutionPolicy Bypass -File .\src\build.ps1
```

`src\build.ps1` 会先调用 `src\FindPhoneHelper\build.ps1` 编译辅助 APK（`src\FindPhoneHelper\bin\FindPhoneHelper.apk`，使用 Android SDK 34 的 `aapt2`/`d8`/`zipalign`/`apksigner`；会编译 `src\FindPhoneHelper\src` 下的全部 Java 类，包括找手机界面、开机任务和 Wi-Fi 信息接收器），再把 APK 作为内嵌资源编入 `BatteryCare.exe`。PC 端原生无线调试逻辑在 `src\NativeWirelessService.cs`，mDNS 发现/连接在 `src\ScrcpyService.cs`。构建产物会复制到本目录的 `BatteryCare.exe`。

## 说明

- 这是非官方工具，使用风险自负。
- 充电阈值是固件接口；不同 BIOS 版本可能行为不同。程序会限制参数范围，并提供“恢复充满”作为兜底。
- 不包含“智能充电”（AI 自适应充电）。该功能是另一套固件逻辑，需要额外逆向；如需要可以后续单独添加。
- 程序不联网、不上传数据；只在本机读写 Windows WMI 和本地设置文件。
